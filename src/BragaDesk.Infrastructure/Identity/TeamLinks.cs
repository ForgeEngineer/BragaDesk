using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Auth;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Identity;

/// <summary>
/// For whoever has a link and is not signed in. There is no account in a token here, so the tenant filter is lifted, and the
/// only way in is the hash of a random token of 256 bits: account, email and role are read from the link it finds.
/// </summary>
public sealed class TeamLinks(AppDbContext db, UserManager<AppUser> users, IUserAccess access, IRefreshTokenService refreshTokens, IClock clock, INewUserSetup setup) : ITeamLinks
{
    private const int TokenMaxLength = 200;

    public async Task<Result<OpenInviteDto>> OpenInviteAsync(string? token, CancellationToken cancellationToken)
    {
        if (await FindAsync(token, TeamLinkKind.Invite, cancellationToken) is not { } link)
        {
            return AuthErrors.LinkNotValid;
        }

        var account = await db.Accounts.Where(a => a.Id == link.AccountId).Select(a => a.Name).FirstAsync(cancellationToken);
        var by = await db.Users.Where(u => u.Id == link.CreatedByUserId).Select(u => u.Name).FirstAsync(cancellationToken);
        return new OpenInviteDto(account, by, link.Email, link.Role, await users.FindByEmailAsync(link.Email) is not null);
    }

    public async Task<Result<AuthUser>> AcceptInviteAsync(string? token, string name, string password, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await TakeTurnAsync(() => FindAsync(token, TeamLinkKind.Invite, cancellationToken), cancellationToken) is not { } link)
        {
            return AuthErrors.LinkNotValid;
        }

        var user = AppUser.Create(link.AccountId, link.Email, name, clock.UtcNow);
        try
        {
            var created = await users.CreateAsync(user, password);
            if (!created.Succeeded)
            {
                var error = IdentityService.ToError(created.Errors);
                return error == AuthErrors.EmailTaken ? AuthErrors.InvitedEmailTaken : error;
            }
        }
        catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
        {
            return AuthErrors.InvitedEmailTaken; // somebody registered with it in this very moment: the unique index decides
        }

        await setup.PrepareAsync(user, cancellationToken);
        var added = await users.AddToRoleAsync(user, link.Role);
        if (!added.Succeeded)
        {
            throw new InvalidOperationException("Could not add the role: " + string.Join(", ", added.Errors.Select(e => e.Code)));
        }

        link.Use(user.Id, clock.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new AuthUser(user.Id, user.Email!, user.Name, user.AccountId, link.Role);
    }

    public async Task<Result<OpenResetDto>> OpenResetAsync(string? token, CancellationToken cancellationToken)
    {
        if (await FindResetAsync(token, cancellationToken) is not { } link || await RoleForResetAsync(link, cancellationToken) is null)
        {
            return AuthErrors.LinkNotValid;
        }

        return await db.Users.Where(u => u.Id == link.UserId).Select(u => new OpenResetDto(u.Name, u.Email!)).FirstAsync(cancellationToken);
    }

    public async Task<Result<AuthUser>> ResetPasswordAsync(string? token, string password, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await TakeTurnAsync(() => FindResetAsync(token, cancellationToken), cancellationToken) is not { } link
            || await RoleForResetAsync(link, cancellationToken) is not { } role
            || await users.FindByIdAsync(link.UserId!.Value.ToString()) is not { } user)
        {
            return AuthErrors.LinkNotValid;
        }

        // Not committed when the new one is refused, so the old password stays until there is another.
        await users.RemovePasswordAsync(user);
        var set = await users.AddPasswordAsync(user, password);
        if (!set.Succeeded)
        {
            return IdentityService.ToError(set.Errors);
        }

        await users.SetLockoutEndDateAsync(user, null);
        await users.ResetAccessFailedCountAsync(user);
        await refreshTokens.RevokeAllAsync(user.Id, cancellationToken);
        link.Use(user.Id, clock.UtcNow);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new AuthUser(user.Id, user.Email!, user.Name, user.AccountId, role);
    }

    // The role they have now; null when this link is not for them. A link from the team is never for a manager, and none is for
    // somebody who was removed since.
    private async Task<string?> RoleForResetAsync(TeamLink link, CancellationToken ct) =>
        await access.FindAsync(link.UserId!.Value, ct) is { } user && user.AccountId == link.AccountId
            && (!user.IsManager || link.Kind == TeamLinkKind.ServerReset)
                ? user.IsManager ? UserRoles.Owner : UserRoles.Member
                : null;

    private async Task<TeamLink?> FindResetAsync(string? token, CancellationToken ct) =>
        await FindAsync(token, TeamLinkKind.PasswordReset, ct) ?? await FindAsync(token, TeamLinkKind.ServerReset, ct);

    /// <summary>The link, once nobody else can use it or change the team any more; null when it doesn't work (now).</summary>
    private async Task<TeamLink?> TakeTurnAsync(Func<Task<TeamLink?>> find, CancellationToken ct)
    {
        if (await find() is not { } found)
        {
            return null;
        }

        await db.WaitForTeamAsync(found.AccountId, ct);
        db.ChangeTracker.Clear(); // what was read before waiting is old
        return await find();
    }

    private async Task<TeamLink?> FindAsync(string? token, TeamLinkKind kind, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token) || token.Length > TokenMaxLength)
        {
            return null;
        }

        var hash = RefreshTokenHasher.Hash(token);
        var link = await db.TeamLinks.IgnoreQueryFilters([QueryFilterNames.Tenant]).FirstOrDefaultAsync(l => l.TokenHash == hash && l.Kind == kind, ct);
        var now = clock.UtcNow;
        return link is not null && link.Works(now) && !await db.Accounts.AnyAsync(a => a.Id == link.AccountId && a.EndsUtc <= now, ct) ? link : null;
    }
}

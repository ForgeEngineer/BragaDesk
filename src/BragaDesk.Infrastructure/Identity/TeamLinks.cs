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
public sealed class TeamLinks(AppDbContext db, UserManager<AppUser> users, IUserAccess access, IRefreshTokenService refreshTokens, IClock clock) : ITeamLinks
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
        if (await TakeTurnAsync(token, TeamLinkKind.Invite, cancellationToken) is not { } link)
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
        if (await FindAsync(token, TeamLinkKind.PasswordReset, cancellationToken) is not { } link || !await IsMemberAsync(link, cancellationToken))
        {
            return AuthErrors.LinkNotValid;
        }

        return await db.Users.Where(u => u.Id == link.UserId).Select(u => new OpenResetDto(u.Name, u.Email!)).FirstAsync(cancellationToken);
    }

    public async Task<Result<AuthUser>> ResetPasswordAsync(string? token, string password, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await TakeTurnAsync(token, TeamLinkKind.PasswordReset, cancellationToken) is not { } link
            || !await IsMemberAsync(link, cancellationToken)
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
        return new AuthUser(user.Id, user.Email!, user.Name, user.AccountId, link.Role);
    }

    // Never for a manager, and not for somebody who was removed since.
    private async Task<bool> IsMemberAsync(TeamLink link, CancellationToken ct) =>
        await access.FindAsync(link.UserId!.Value, ct) is { IsManager: false } user && user.AccountId == link.AccountId;

    /// <summary>The link, once nobody else can use it or change the team any more; null when it doesn't work (now).</summary>
    private async Task<TeamLink?> TakeTurnAsync(string? token, TeamLinkKind kind, CancellationToken ct)
    {
        if (await FindAsync(token, kind, ct) is not { } found)
        {
            return null;
        }

        await db.WaitForTeamAsync(found.AccountId, ct);
        db.ChangeTracker.Clear(); // what was read before waiting is old
        return await FindAsync(token, kind, ct);
    }

    private async Task<TeamLink?> FindAsync(string? token, TeamLinkKind kind, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token) || token.Length > TokenMaxLength)
        {
            return null;
        }

        var hash = RefreshTokenHasher.Hash(token);
        var link = await db.TeamLinks.IgnoreQueryFilters([QueryFilterNames.Tenant]).FirstOrDefaultAsync(l => l.TokenHash == hash && l.Kind == kind, ct);
        return link is not null && link.Works(clock.UtcNow) ? link : null;
    }
}

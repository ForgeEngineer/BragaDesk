using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Auth;
using BragaDesk.Application.Features.Demo;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Identity;

/// <summary>Users through <see cref="UserManager{TUser}"/> only (AppUser is outside the tenant filter on purpose).</summary>
public sealed class IdentityService(
    UserManager<AppUser> users,
    AppDbContext db,
    IRefreshTokenService refreshTokens,
    IUserAccess access,
    TimeProvider clock) : IIdentityService
{
    // Hash of a throw-away password, verified when the email is unknown so that "no such user" takes about as long
    // as "wrong password" and timing does not reveal which emails exist.
    private static readonly Lazy<string> DummyHash = new(() =>
        new PasswordHasher<AppUser>().HashPassword(null!, Guid.NewGuid().ToString()));

    public async Task<Result<AuthUser>> RegisterAsync(
        string email,
        string password,
        string name,
        string accountName,
        CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var registered = await RegisterInAsync(Account.Create(accountName), email, password, name, cancellationToken);
        if (registered.IsSuccess)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return registered; // not committed: disposing the transaction undoes everything
    }

    /// <summary>The account with its first user, a manager. The caller has a transaction, and commits it only after a success.</summary>
    internal async Task<Result<AuthUser>> RegisterInAsync(Account account, string email, string password, string name, CancellationToken cancellationToken)
    {
        db.Accounts.Add(account);
        await db.SaveChangesAsync(cancellationToken);

        var user = AppUser.Create(account.Id, email, name, clock.GetUtcNow().UtcDateTime);
        var created = await users.CreateAsync(user, password);
        if (!created.Succeeded)
        {
            return ToError(created.Errors);
        }

        var roleAdded = await users.AddToRoleAsync(user, UserRoles.Owner);
        if (!roleAdded.Succeeded)
        {
            throw new InvalidOperationException(
                "Could not add the Owner role: " + string.Join(", ", roleAdded.Errors.Select(e => e.Code)));
        }

        return new AuthUser(user.Id, user.Email!, user.Name, user.AccountId, UserRoles.Owner);
    }

    public async Task<Result<AuthUser>> CheckCredentialsAsync(
        string email,
        string password,
        CancellationToken cancellationToken)
    {
        var user = await users.FindByEmailAsync(email);
        if (user is null)
        {
            users.PasswordHasher.VerifyHashedPassword(null!, DummyHash.Value, password);
            return AuthErrors.InvalidCredentials;
        }

        // Same answer while locked out, even for the right password (CheckPasswordSignInAsync behaves the same way).
        if (await users.IsLockedOutAsync(user))
        {
            return AuthErrors.InvalidCredentials;
        }

        if (!await users.CheckPasswordAsync(user, password))
        {
            await users.AccessFailedAsync(user);
            return AuthErrors.InvalidCredentials;
        }

        // Removed from the team. Said like a wrong password: whoever asks may not be them.
        if (user.DeactivatedUtc is not null)
        {
            return AuthErrors.InvalidCredentials;
        }

        // Only after the right password, so nobody else learns that there was such an account.
        if (await access.FindAsync(user.Id, cancellationToken) is null)
        {
            return DemoErrors.Ended;
        }

        if (await users.GetAccessFailedCountAsync(user) > 0)
        {
            await users.ResetAccessFailedCountAsync(user);
        }

        return await ToAuthUserAsync(user);
    }

    public async Task<AuthUser?> FindByIdAsync(Guid userId, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        return user is null || await access.FindAsync(userId, cancellationToken) is null ? null : await ToAuthUserAsync(user);
    }

    public async Task<Result<AuthUser>> ChangePasswordAsync(
        Guid userId,
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return Error.NotFound();
        }

        // Counts toward lockout like sign-in, so a borrowed session can't be used to guess the password.
        if (await users.IsLockedOutAsync(user))
        {
            return WrongCurrentPassword;
        }

        if (!await users.CheckPasswordAsync(user, currentPassword))
        {
            await users.AccessFailedAsync(user);
            return WrongCurrentPassword;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var changed = await users.ChangePasswordAsync(user, currentPassword, newPassword);
        if (!changed.Succeeded)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Error.Validation(new Dictionary<string, string[]>
            {
                ["newPassword"] = changed.Errors.Select(e => e.Description).Distinct().ToArray(),
            });
        }

        await users.ResetAccessFailedCountAsync(user);
        await refreshTokens.RevokeAllAsync(userId, cancellationToken);

        // They know a password again, so a link to choose one has no use left.
        var now = clock.GetUtcNow().UtcDateTime;
        await db.TeamLinks.Where(l => l.Kind != TeamLinkKind.Invite && l.UserId == userId && l.UsedUtc == null && l.CancelledUtc == null)
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.CancelledUtc, now), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return await ToAuthUserAsync(user);
    }

    public Task<bool> RenameAsync(Guid userId, string name, CancellationToken cancellationToken) =>
        ChangeAsync(userId, user => user.Rename(name));

    public Task<bool> FinishWelcomeAsync(Guid userId, WelcomePart part, CancellationToken cancellationToken) =>
        ChangeAsync(userId, user =>
        {
            var now = clock.GetUtcNow().UtcDateTime;
            if (part == WelcomePart.Introduction)
            {
                user.MarkIntroductionSeen(now);
            }
            else
            {
                user.HideGettingStarted(now);
            }
        });

    private async Task<bool> ChangeAsync(Guid userId, Action<AppUser> change)
    {
        if (await users.FindByIdAsync(userId.ToString()) is not { } user)
        {
            return false;
        }

        change(user);
        var updated = await users.UpdateAsync(user);
        return updated.Succeeded
            ? true
            : throw new InvalidOperationException("Could not save the user: " + string.Join(", ", updated.Errors.Select(e => e.Code)));
    }

    private static Error WrongCurrentPassword { get; } = Error.Validation(new Dictionary<string, string[]>
    {
        ["currentPassword"] = ["That is not your current password. After several wrong tries you have to wait a few minutes."],
    });

    private async Task<AuthUser> ToAuthUserAsync(AppUser user)
    {
        var roles = await users.GetRolesAsync(user);

        // One role per user. Owner wins if data ever holds both.
        var role = roles.Contains(UserRoles.Owner) ? UserRoles.Owner : roles.FirstOrDefault() ?? UserRoles.Member;
        return new AuthUser(user.Id, user.Email!, user.Name, user.AccountId, role)
        {
            IntroductionSeen = user.IntroductionSeenUtc is not null,
            GettingStartedHidden = user.GettingStartedHiddenUtc is not null,
            HasPassword = user.PasswordHash is not null,
        };
    }

    internal static Error ToError(IEnumerable<IdentityError> errors)
    {
        var list = errors.ToList();
        if (list.Any(e => e.Code is nameof(IdentityErrorDescriber.DuplicateEmail)
                          or nameof(IdentityErrorDescriber.DuplicateUserName)))
        {
            return AuthErrors.EmailTaken;
        }

        var fieldErrors = list
            .GroupBy(e => e.Code.StartsWith("Password", StringComparison.Ordinal) ? "password" : "email")
            .ToDictionary(g => g.Key, g => g.Select(e => e.Description).Distinct().ToArray());
        return Error.Validation(fieldErrors);
    }
}

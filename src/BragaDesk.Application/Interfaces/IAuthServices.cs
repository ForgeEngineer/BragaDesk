using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Auth;

namespace BragaDesk.Application.Interfaces;

/// <summary>Users and credentials (ASP.NET Core Identity in Infrastructure). All lookups go through UserManager.</summary>
public interface IIdentityService
{
    /// <summary>
    /// Creates the Account (default settings and modules) and its Owner user in one transaction.
    /// Fails with Validation (weak password, bad email) or Conflict (email taken); nothing is saved on failure.
    /// </summary>
    Task<Result<AuthUser>> RegisterAsync(
        string email,
        string password,
        string name,
        string accountName,
        CancellationToken cancellationToken);

    /// <summary>
    /// Checks email and password, counting failures toward lockout. Unknown email, wrong password and a locked-out
    /// user all return the same <see cref="AuthErrors.InvalidCredentials"/>.
    /// </summary>
    Task<Result<AuthUser>> CheckCredentialsAsync(string email, string password, CancellationToken cancellationToken);

    /// <summary>The user, or null when there is none, they were removed from the team, or their demo account is over.</summary>
    Task<AuthUser?> FindByIdAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>
    /// Changes the password and revokes every refresh token of the user, both or neither. A wrong current password (or a
    /// locked-out user) and a weak new one are Validation errors on <c>currentPassword</c> / <c>newPassword</c>.
    /// </summary>
    Task<Result<AuthUser>> ChangePasswordAsync(Guid userId, string currentPassword, string newPassword, CancellationToken cancellationToken);

    /// <summary>Changes the display name. False when the user no longer exists.</summary>
    Task<bool> RenameAsync(Guid userId, string name, CancellationToken cancellationToken);

    /// <summary>The user is done with the introduction or with "Getting started". False when the user no longer exists.</summary>
    Task<bool> FinishWelcomeAsync(Guid userId, WelcomePart part, CancellationToken cancellationToken);
}

/// <summary>Whether self-registration is open (config <c>Auth:AllowRegistration</c>).</summary>
public interface IRegistrationPolicy
{
    bool IsRegistrationAllowed { get; }

    /// <summary>Shortest password Identity accepts; shown as a hint on the register form.</summary>
    int PasswordMinLength { get; }
}

/// <summary>Mints access tokens (JWT with sub, email, accountId, role).</summary>
public interface IAccessTokenIssuer
{
    AccessToken Issue(AuthUser user);
}

/// <summary>
/// Refresh tokens: random values stored only as hashes, rotated on every use. Presenting a token that was already
/// rotated (reuse) revokes every active token of its user. One that was ended on purpose (signed out, or the password was
/// changed) is only refused: that is another device catching up, not theft.
/// </summary>
public interface IRefreshTokenService
{
    Task<IssuedRefreshToken> IssueAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Revokes the presented token and issues its replacement. Fails with Unauthorized when it is not active.</summary>
    Task<Result<IssuedRefreshToken>> RotateAsync(string? token, CancellationToken cancellationToken);

    /// <summary>Revokes the token if it is active. Unknown or already revoked tokens are ignored.</summary>
    Task RevokeAsync(string? token, CancellationToken cancellationToken);

    /// <summary>Ends every session of the user.</summary>
    Task RevokeAllAsync(Guid userId, CancellationToken cancellationToken);
}

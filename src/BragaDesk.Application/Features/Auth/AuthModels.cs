using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;

namespace BragaDesk.Application.Features.Auth;

/// <summary>A signed-in user as the auth features see it. Never carries a password or a hash.</summary>
public sealed record AuthUser(Guid Id, string Email, string Name, Guid AccountId, string Role)
{
    public bool IntroductionSeen { get; init; }

    public bool GettingStartedHidden { get; init; }
}

/// <summary>What a new user is shown until they finish it or put it away.</summary>
public enum WelcomePart
{
    Introduction = 1,
    GettingStarted = 2,
}

/// <summary>A short-lived access token (JWT) and when it expires.</summary>
public sealed record AccessToken(string Token, DateTime ExpiresUtc);

/// <summary>
/// A refresh token in its raw form. The raw value only ever travels to the client (in the cookie);
/// the database keeps its hash.
/// </summary>
public sealed record IssuedRefreshToken(Guid UserId, string Token, DateTime ExpiresUtc);

/// <summary>
/// Result of register, login and refresh. The API puts <see cref="RefreshToken"/> in an HttpOnly cookie and
/// sends only the access token in the body.
/// </summary>
public sealed record AuthSession(AccessToken AccessToken, IssuedRefreshToken RefreshToken);

/// <summary>Body of register, login and refresh responses.</summary>
public sealed record AuthResponseDto(string AccessToken, DateTime AccessTokenExpiresUtc, string TokenType = "Bearer");

/// <summary>GET /api/v1/auth/me. <see cref="Modules"/> is the account's module flags as an integer.</summary>
public sealed record MeDto(
    Guid UserId,
    string Email,
    string Name,
    Guid AccountId,
    string AccountName,
    string Role,
    int Modules)
{
    /// <summary>The user finished or skipped the introduction, so it is not shown by itself again.</summary>
    public bool IntroductionSeen { get; init; }

    /// <summary>"Getting started" on Today is finished or hidden.</summary>
    public bool GettingStartedHidden { get; init; }

    /// <summary>
    /// Every user of the account, this one included, by name: whose names stand behind the user ids in every other answer. With
    /// only one, the screens say nothing about who did what.
    /// </summary>
    public IReadOnlyList<TeamMember> Team { get; init; } = [];
}

/// <summary>GET /api/v1/auth/registration (anonymous): whether the sign-in screen offers "Create an account".</summary>
public sealed record RegistrationDto(bool IsOpen, int PasswordMinLength);

/// <summary>Stable error codes of the auth feature.</summary>
public static class AuthErrors
{
    public const string InvalidCredentialsCode = "auth.invalid_credentials";
    public const string EmailTakenCode = "auth.email_taken";
    public const string InvalidRefreshTokenCode = "auth.invalid_refresh_token";

    /// <summary>
    /// One error for unknown email, wrong password and locked-out user alike, so the response never tells
    /// whether an email is registered.
    /// </summary>
    public static Error InvalidCredentials { get; } = Error.Unauthorized(
        InvalidCredentialsCode,
        "Sign-in failed. Check your email and password, or wait a few minutes and try again.");

    public static Error EmailTaken { get; } = Error.Conflict(
        EmailTakenCode,
        "An account with this email already exists. Try signing in instead.");

    public static Error InvalidRefreshToken { get; } = Error.Unauthorized(
        InvalidRefreshTokenCode,
        "Your session has ended. Please sign in again.");
}

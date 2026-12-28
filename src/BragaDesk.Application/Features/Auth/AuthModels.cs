using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Demo;
using BragaDesk.Application.Interfaces;

namespace BragaDesk.Application.Features.Auth;

/// <summary>A signed-in user as the auth features see it. Never carries a password or a hash.</summary>
public sealed record AuthUser(Guid Id, string Email, string Name, Guid AccountId, string Role)
{
    public bool IntroductionSeen { get; init; }

    public bool GettingStartedHidden { get; init; }

    /// <summary>False only for the invented people of the demo.</summary>
    public bool HasPassword { get; init; } = true;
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
    /// Everybody on the team, this user included, by name: whose names stand behind the user ids in every other answer. With
    /// only one, the screens say nothing about who did what.
    /// </summary>
    public IReadOnlyList<TeamMember> Team { get; init; } = [];

    /// <summary>Who was removed from it. Their names stay in the history; nothing can be given to them.</summary>
    public IReadOnlyList<TeamMember> LeftTeam { get; init; } = [];

    /// <summary>Only in the public demo.</summary>
    public DemoDto? Demo { get; init; }
}

/// <summary>GET /api/v1/auth/registration (anonymous): whether the sign-in screen offers "Create an account".</summary>
public sealed record RegistrationDto(bool IsOpen, int PasswordMinLength);

/// <summary>Stable error codes of the auth feature.</summary>
public static class AuthErrors
{
    public const string InvalidCredentialsCode = "auth.invalid_credentials";
    public const string EmailTakenCode = "auth.email_taken";
    public const string InvalidRefreshTokenCode = "auth.invalid_refresh_token";
    public const string LinkNotValidCode = "auth.link_not_valid";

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

    /// <summary>For whoever has a valid invite, and nobody else: anyone else is never told that an email is known.</summary>
    public static Error InvitedEmailTaken { get; } = Error.Conflict(
        EmailTakenCode,
        "There is a user with this email already, and one email belongs to one business. Ask for an invite to another email address.");

    /// <summary>One answer for a link that expired, was used, was cancelled or never existed.</summary>
    public static Error LinkNotValid { get; } = Error.NotFound(
        LinkNotValidCode,
        "This link doesn't work. It may be too old, or used already. Ask the person who gave it to you for a new one.");

    public static Error InvalidRefreshToken { get; } = Error.Unauthorized(
        InvalidRefreshTokenCode,
        "Your session has ended. Please sign in again.");
}

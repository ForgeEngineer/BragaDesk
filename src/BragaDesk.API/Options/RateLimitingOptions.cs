namespace BragaDesk.API.Options;

/// <summary>
/// Limits per fixed window: the anonymous auth endpoints per client IP, the AI and mail endpoints per user. Bound from <c>RateLimiting</c>;
/// the defaults here are the real values (no env var needed).
/// </summary>
public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    /// <summary>Policy for register, login and change password (password guessing).</summary>
    public const string CredentialsPolicy = "auth-credentials";

    /// <summary>Policy for refresh (called by the PWA every ~15 minutes, so looser).</summary>
    public const string RefreshPolicy = "auth-refresh";

    /// <summary>Policy for whatever asks the AI, per signed-in user.</summary>
    public const string AiPolicy = "ai";

    /// <summary>Policy for whatever talks to a mail server, per signed-in user.</summary>
    public const string MailPolicy = "mail";

    public int CredentialsPermitLimit { get; set; } = 10;

    public int RefreshPermitLimit { get; set; } = 30;

    public int AiPermitLimit { get; set; } = 15;

    public int MailPermitLimit { get; set; } = 20;

    public int WindowSeconds { get; set; } = 60;
}

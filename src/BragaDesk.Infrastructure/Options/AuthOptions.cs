namespace BragaDesk.Infrastructure.Options;

/// <summary>Bound from the <c>Auth</c> section (env vars <c>Auth__AllowRegistration</c>, <c>Auth__RefreshTokenDays</c>).</summary>
public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    /// <summary>Self-registration. Off unless configured: a closed install answers 404 on register.</summary>
    public bool AllowRegistration { get; set; }

    /// <summary>Refresh-token (and refresh-cookie) lifetime.</summary>
    public int RefreshTokenDays { get; set; } = 14;
}

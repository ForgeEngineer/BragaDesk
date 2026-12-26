namespace BragaDesk.API.Options;

/// <summary>
/// Bound from the <c>Jwt</c> section (env vars <c>Jwt__Issuer</c>, <c>Jwt__Audience</c>, <c>Jwt__SigningKey</c>).
/// Lives in the API because both sides of the access token are here: validation (composition root) and issuing
/// (<c>Security/JwtAccessTokenIssuer</c>).
/// </summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    /// <summary>HMAC-SHA256 needs a key of at least 256 bits.</summary>
    public const int MinSigningKeyBytes = 32;

    public string Issuer { get; set; } = string.Empty;

    public string Audience { get; set; } = string.Empty;

    public string SigningKey { get; set; } = string.Empty;

    /// <summary>Access-token lifetime (§7: short-lived).</summary>
    public int AccessTokenMinutes { get; set; } = 15;
}

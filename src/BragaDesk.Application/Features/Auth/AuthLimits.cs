namespace BragaDesk.Application.Features.Auth;

/// <summary>Input bounds for the auth endpoints (the password policy itself lives in the Identity setup).</summary>
public static class AuthLimits
{
    /// <summary>Upper bound only, so a huge body can't make hashing expensive.</summary>
    public const int PasswordMaxLength = 128;

    /// <summary>Refresh tokens are 32 random bytes in base64url (43 chars); anything far longer is not ours.</summary>
    public const int RefreshTokenMaxLength = 200;
}

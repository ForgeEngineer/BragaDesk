using BragaDesk.Domain.Common;

namespace BragaDesk.Infrastructure.Identity;

/// <summary>
/// One refresh token. Only the SHA-256 hash of the raw value is stored. A token is used once: rotation revokes it
/// and links it to its replacement. A revoked token presented again means it leaked (reuse), and every active
/// token of the user is revoked.
/// </summary>
public sealed class RefreshToken : BaseEntity
{
    private RefreshToken()
    {
        TokenHash = string.Empty;
    }

    public Guid UserId { get; private set; }

    /// <summary>Hex SHA-256 of the raw token (<see cref="RefreshTokenHasher.Hash"/>).</summary>
    public string TokenHash { get; private set; }

    public DateTime ExpiresUtc { get; private set; }

    public DateTime? RevokedUtc { get; private set; }

    /// <summary>The token that replaced this one when it was rotated; null if revoked without a replacement.</summary>
    public Guid? ReplacedByTokenId { get; private set; }

    public bool IsRevoked => RevokedUtc is not null;

    /// <summary>Creates a token for <paramref name="userId"/> and returns it with its raw value (never stored).</summary>
    public static (RefreshToken Token, string RawValue) Issue(Guid userId, DateTime utcNow, TimeSpan lifetime)
    {
        if (userId == Guid.Empty)
        {
            throw new ArgumentException("UserId is required.", nameof(userId));
        }

        if (lifetime <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(lifetime), "Lifetime must be positive.");
        }

        var raw = RefreshTokenHasher.Generate();
        var token = new RefreshToken
        {
            UserId = userId,
            TokenHash = RefreshTokenHasher.Hash(raw),
            ExpiresUtc = utcNow + lifetime,
        };
        return (token, raw);
    }

    public bool IsExpired(DateTime utcNow) => utcNow >= ExpiresUtc;

    public bool IsActive(DateTime utcNow) => !IsRevoked && !IsExpired(utcNow);

    /// <summary>Revokes the token. Revoking twice keeps the first time and replacement.</summary>
    public void Revoke(DateTime utcNow, Guid? replacedByTokenId = null)
    {
        if (IsRevoked)
        {
            return;
        }

        RevokedUtc = utcNow;
        ReplacedByTokenId = replacedByTokenId;
    }

    /// <summary>Rotation: revokes this token and issues its replacement for the same user.</summary>
    public (RefreshToken Token, string RawValue) Rotate(DateTime utcNow, TimeSpan lifetime)
    {
        if (!IsActive(utcNow))
        {
            throw new InvalidOperationException("Only an active refresh token can be rotated.");
        }

        var next = Issue(UserId, utcNow, lifetime);
        Revoke(utcNow, next.Token.Id);
        return next;
    }
}

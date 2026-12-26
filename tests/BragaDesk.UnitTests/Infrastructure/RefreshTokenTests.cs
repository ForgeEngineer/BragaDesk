using BragaDesk.Infrastructure.Identity;

namespace BragaDesk.UnitTests.Infrastructure;

public sealed class RefreshTokenTests
{
    private static readonly Guid UserId = Guid.CreateVersion7();
    private static readonly DateTime Now = new(2026, 12, 16, 15, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(14);

    [Fact]
    public void Hash_is_deterministic_hex_sha256_and_differs_from_the_raw_value()
    {
        var raw = RefreshTokenHasher.Generate();

        var hash = RefreshTokenHasher.Hash(raw);

        Assert.Equal(hash, RefreshTokenHasher.Hash(raw));
        Assert.Equal(RefreshTokenHasher.HashLength, hash.Length);
        Assert.Matches("^[0-9A-F]+$", hash);
        Assert.NotEqual(raw, hash);
        Assert.NotEqual(hash, RefreshTokenHasher.Hash(raw + "x"));
    }

    [Fact]
    public void Known_value_hashes_to_its_sha256()
    {
        // SHA-256("abc"), a published test vector.
        Assert.Equal(
            "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD",
            RefreshTokenHasher.Hash("abc"));
    }

    [Fact]
    public void Generated_tokens_are_random_url_safe_and_256_bits()
    {
        var tokens = Enumerable.Range(0, 100).Select(_ => RefreshTokenHasher.Generate()).ToList();

        Assert.Equal(100, tokens.Distinct().Count());
        Assert.All(tokens, t =>
        {
            Assert.Equal(43, t.Length); // 32 bytes in unpadded base64url
            Assert.Matches("^[A-Za-z0-9_-]+$", t);
        });
    }

    [Fact]
    public void Issue_stores_only_the_hash_and_sets_the_expiry()
    {
        var (token, raw) = RefreshToken.Issue(UserId, Now, Lifetime);

        Assert.Equal(UserId, token.UserId);
        Assert.Equal(RefreshTokenHasher.Hash(raw), token.TokenHash);
        Assert.NotEqual(raw, token.TokenHash);
        Assert.Equal(Now + Lifetime, token.ExpiresUtc);
        Assert.True(token.IsActive(Now));
        Assert.Null(token.RevokedUtc);
    }

    [Fact]
    public void A_token_is_inactive_once_expired_or_revoked()
    {
        var (expiring, _) = RefreshToken.Issue(UserId, Now, Lifetime);
        Assert.True(expiring.IsActive(Now + Lifetime - TimeSpan.FromSeconds(1)));
        Assert.False(expiring.IsActive(Now + Lifetime));

        var (revoked, _) = RefreshToken.Issue(UserId, Now, Lifetime);
        revoked.Revoke(Now);
        Assert.False(revoked.IsActive(Now));
    }

    [Fact]
    public void Rotate_revokes_the_old_token_and_links_a_new_one_for_the_same_user()
    {
        var (old, oldRaw) = RefreshToken.Issue(UserId, Now, Lifetime);
        var later = Now.AddMinutes(15);

        var (next, nextRaw) = old.Rotate(later, Lifetime);

        Assert.True(old.IsRevoked);
        Assert.Equal(later, old.RevokedUtc);
        Assert.Equal(next.Id, old.ReplacedByTokenId);

        Assert.Equal(UserId, next.UserId);
        Assert.True(next.IsActive(later));
        Assert.NotEqual(oldRaw, nextRaw);
        Assert.NotEqual(old.TokenHash, next.TokenHash);
        Assert.Equal(later + Lifetime, next.ExpiresUtc);
    }

    [Fact]
    public void Only_an_active_token_can_be_rotated()
    {
        var (revoked, _) = RefreshToken.Issue(UserId, Now, Lifetime);
        revoked.Revoke(Now);
        var (expired, _) = RefreshToken.Issue(UserId, Now, Lifetime);

        Assert.Throws<InvalidOperationException>(() => revoked.Rotate(Now, Lifetime));
        Assert.Throws<InvalidOperationException>(() => expired.Rotate(Now + Lifetime, Lifetime));
    }

    [Fact]
    public void Revoking_twice_keeps_the_first_time_and_replacement()
    {
        var (token, _) = RefreshToken.Issue(UserId, Now, Lifetime);
        var replacement = Guid.CreateVersion7();

        token.Revoke(Now, replacement);
        token.Revoke(Now.AddHours(1));

        Assert.Equal(Now, token.RevokedUtc);
        Assert.Equal(replacement, token.ReplacedByTokenId);
    }

    [Fact]
    public void Issue_guards_user_and_lifetime()
    {
        Assert.Throws<ArgumentException>(() => RefreshToken.Issue(Guid.Empty, Now, Lifetime));
        Assert.Throws<ArgumentOutOfRangeException>(() => RefreshToken.Issue(UserId, Now, TimeSpan.Zero));
    }
}

using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Auth;
using BragaDesk.Application.Features.Demo;
using BragaDesk.Application.Interfaces;
using BragaDesk.Infrastructure.Options;
using BragaDesk.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BragaDesk.Infrastructure.Identity;

/// <summary>
/// Stores refresh tokens hashed, rotates them on every use, and treats reuse of a rotated token as theft:
/// every active token of that user is revoked, which signs them out everywhere. A token revoked without a replacement was
/// ended on purpose (sign-out, password change); presenting it is only refused, or a second device waking up after a
/// password change would sign out the session that changed it.
/// </summary>
public sealed class RefreshTokenService(
    AppDbContext db,
    IUserAccess access,
    DemoMode demo,
    IOptions<AuthOptions> options,
    TimeProvider clock,
    ILogger<RefreshTokenService> logger) : IRefreshTokenService
{
    private TimeSpan Lifetime => TimeSpan.FromDays(options.Value.RefreshTokenDays);

    private DateTime UtcNow => clock.GetUtcNow().UtcDateTime;

    public async Task<IssuedRefreshToken> IssueAsync(Guid userId, CancellationToken cancellationToken)
    {
        var (token, raw) = RefreshToken.Issue(userId, UtcNow, Lifetime);
        db.RefreshTokens.Add(token);
        await db.SaveChangesAsync(cancellationToken);
        return new IssuedRefreshToken(userId, raw, token.ExpiresUtc);
    }

    public async Task<Result<IssuedRefreshToken>> RotateAsync(string? token, CancellationToken cancellationToken)
    {
        var current = await FindAsync(token, cancellationToken);
        if (current is null)
        {
            // In the demo a sign-in is deleted only together with its account, so an unknown one means that the account is gone.
            return demo.IsOn && !string.IsNullOrEmpty(token) ? DemoErrors.Ended : AuthErrors.InvalidRefreshToken;
        }

        // Before anything is changed, so that every tab and every device hears the reason, however often they ask.
        if (await access.IsOverAsync(current.UserId, cancellationToken))
        {
            return DemoErrors.Ended;
        }

        var now = UtcNow;
        if (current.IsRevoked)
        {
            await TreatAsReuseIfRotatedAsync(current, now, cancellationToken);
            return AuthErrors.InvalidRefreshToken;
        }

        if (current.IsExpired(now))
        {
            return AuthErrors.InvalidRefreshToken;
        }

        var (next, raw) = current.Rotate(now, Lifetime);
        db.RefreshTokens.Add(next);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another request rotated or revoked the same token first (RevokedUtc is a concurrency token). Rotated is reuse too.
            db.ChangeTracker.Clear();
            if (await FindAsync(token, cancellationToken) is { } stored)
            {
                await TreatAsReuseIfRotatedAsync(stored, now, cancellationToken);
            }

            return AuthErrors.InvalidRefreshToken;
        }

        return new IssuedRefreshToken(current.UserId, raw, next.ExpiresUtc);
    }

    public async Task RevokeAsync(string? token, CancellationToken cancellationToken)
    {
        var current = await FindAsync(token, cancellationToken);
        if (current is null || current.IsRevoked)
        {
            return;
        }

        current.Revoke(UtcNow);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Revoked meanwhile by another request; the goal is reached.
            db.ChangeTracker.Clear();
        }
    }

    public async Task RevokeAllAsync(Guid userId, CancellationToken cancellationToken)
    {
        // Again until nothing is left: a refresh that was running at the same time may have added a token meanwhile.
        int revoked;
        do
        {
            var now = UtcNow;
            revoked = await db.RefreshTokens
                .Where(t => t.UserId == userId && t.RevokedUtc == null)
                .ExecuteUpdateAsync(set => set.SetProperty(t => t.RevokedUtc, now).SetProperty(t => t.UpdatedUtc, now), cancellationToken);
        }
        while (revoked > 0);
    }

    private Task TreatAsReuseIfRotatedAsync(RefreshToken token, DateTime now, CancellationToken cancellationToken) =>
        token.ReplacedByTokenId is null ? Task.CompletedTask : RevokeAllForUserAsync(token.UserId, now, cancellationToken);

    private async Task<RefreshToken?> FindAsync(string? token, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(token))
        {
            return null;
        }

        var hash = RefreshTokenHasher.Hash(token);
        return await db.RefreshTokens.SingleOrDefaultAsync(t => t.TokenHash == hash, cancellationToken);
    }

    private async Task RevokeAllForUserAsync(Guid userId, DateTime now, CancellationToken cancellationToken)
    {
        logger.LogWarning("Refresh token reuse detected for user {UserId}; revoking all of their refresh tokens.", userId);

        var active = await db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedUtc == null)
            .ToListAsync(cancellationToken);
        foreach (var t in active)
        {
            t.Revoke(now);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

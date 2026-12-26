using BragaDesk.Application.Interfaces;

namespace BragaDesk.Application.Features.Auth;

/// <summary>Starts a session for a user: a new access token plus a new refresh token.</summary>
public sealed class AuthSessionFactory(IAccessTokenIssuer accessTokens, IRefreshTokenService refreshTokens)
{
    public async Task<AuthSession> StartAsync(AuthUser user, CancellationToken cancellationToken)
    {
        var refresh = await refreshTokens.IssueAsync(user.Id, cancellationToken);
        return new AuthSession(accessTokens.Issue(user), refresh);
    }
}

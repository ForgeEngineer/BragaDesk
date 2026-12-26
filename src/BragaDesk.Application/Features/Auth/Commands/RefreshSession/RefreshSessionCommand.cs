using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using MediatR;

namespace BragaDesk.Application.Features.Auth.Commands.RefreshSession;

/// <summary>Trades a refresh token (from the cookie) for a new access token and a new refresh token.</summary>
public sealed record RefreshSessionCommand(string? RefreshToken) : IRequest<Result<AuthSession>>, IAllowedWhenReadOnly;

public sealed class RefreshSessionCommandHandler(
    IRefreshTokenService refreshTokens,
    IIdentityService identity,
    IAccessTokenIssuer accessTokens) : IRequestHandler<RefreshSessionCommand, Result<AuthSession>>
{
    public async Task<Result<AuthSession>> Handle(RefreshSessionCommand request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(request.RefreshToken) || request.RefreshToken.Length > AuthLimits.RefreshTokenMaxLength)
        {
            return AuthErrors.InvalidRefreshToken;
        }

        var rotated = await refreshTokens.RotateAsync(request.RefreshToken, cancellationToken);
        if (rotated.IsFailure)
        {
            return rotated.Error!;
        }

        // Role and account are read again, so a change since the last sign-in shows up in the new token.
        var user = await identity.FindByIdAsync(rotated.Value.UserId, cancellationToken);
        if (user is null)
        {
            await refreshTokens.RevokeAsync(rotated.Value.Token, cancellationToken);
            return AuthErrors.InvalidRefreshToken;
        }

        return new AuthSession(accessTokens.Issue(user), rotated.Value);
    }
}

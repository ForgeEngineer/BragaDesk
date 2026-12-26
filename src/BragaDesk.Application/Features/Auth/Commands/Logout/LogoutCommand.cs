using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using MediatR;

namespace BragaDesk.Application.Features.Auth.Commands.Logout;

/// <summary>Revokes the refresh token from the cookie. Always succeeds, so signing out never gets stuck.</summary>
public sealed record LogoutCommand(string? RefreshToken) : IRequest<Result>, IAllowedWhenReadOnly;

public sealed class LogoutCommandHandler(IRefreshTokenService refreshTokens) : IRequestHandler<LogoutCommand, Result>
{
    public async Task<Result> Handle(LogoutCommand request, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(request.RefreshToken) && request.RefreshToken.Length <= AuthLimits.RefreshTokenMaxLength)
        {
            await refreshTokens.RevokeAsync(request.RefreshToken, cancellationToken);
        }

        return Result.Success();
    }
}

using BragaDesk.API.Security;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Auth;
using Microsoft.AspNetCore.Mvc;

namespace BragaDesk.API.Common;

/// <summary>
/// Turns an <see cref="AuthSession"/> result into a response: the refresh token goes into the HttpOnly cookie, only
/// the access token goes into the body. A failed refresh also clears the cookie.
/// </summary>
public static class AuthResultExtensions
{
    public static IActionResult ToAuthResponse(this Result<AuthSession> result, ControllerBase controller, bool clearCookieOnFailure = false)
    {
        if (result.IsFailure)
        {
            if (clearCookieOnFailure)
            {
                RefreshCookie.Delete(controller.Response);
            }

            return Result<AuthResponseDto>.Failure(result.Error!).ToActionResult(controller);
        }

        var session = result.Value;
        RefreshCookie.Write(controller.Response, session.RefreshToken.Token, session.RefreshToken.ExpiresUtc);
        controller.Response.Headers.CacheControl = "no-store";
        return controller.Ok(new AuthResponseDto(session.AccessToken.Token, session.AccessToken.ExpiresUtc));
    }
}

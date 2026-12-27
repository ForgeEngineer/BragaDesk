using BragaDesk.API.Common;
using BragaDesk.API.Options;
using BragaDesk.API.Security;
using BragaDesk.Application.Features.Auth;
using BragaDesk.Application.Features.Auth.Commands.ChangePassword;
using BragaDesk.Application.Features.Auth.Commands.FinishWelcome;
using BragaDesk.Application.Features.Auth.Commands.Login;
using BragaDesk.Application.Features.Auth.Commands.Logout;
using BragaDesk.Application.Features.Auth.Commands.RefreshSession;
using BragaDesk.Application.Features.Auth.Commands.Register;
using BragaDesk.Application.Features.Auth.Commands.UpdateProfile;
using BragaDesk.Application.Features.Auth.Queries.GetMe;
using BragaDesk.Application.Features.Auth.Queries.GetRegistration;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BragaDesk.API.Controllers;

[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController(IMediator mediator) : ControllerBase
{
    /// <summary>POST /api/v1/auth/register — creates an Account and its Owner, signs in. 404 when registration is closed.</summary>
    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingOptions.CredentialsPolicy)]
    public async Task<IActionResult> Register(RegisterRequest body, CancellationToken ct) =>
        (await mediator.Send(new RegisterCommand(body.Email, body.Password, body.Name, body.AccountName), ct)).ToAuthResponse(this);

    /// <summary>GET /api/v1/auth/registration — whether registration is open, so the PWA can hide the register screen.</summary>
    [HttpGet("registration")]
    [AllowAnonymous]
    public async Task<IActionResult> GetRegistration(CancellationToken ct) =>
        (await mediator.Send(new GetRegistrationQuery(), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/auth/login — wrong email and wrong password give the same 401.</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingOptions.CredentialsPolicy)]
    public async Task<IActionResult> Login(LoginRequest body, CancellationToken ct) =>
        (await mediator.Send(new LoginCommand(body.Email, body.Password), ct)).ToAuthResponse(this);

    /// <summary>POST /api/v1/auth/refresh — rotates the refresh cookie and returns a new access token.</summary>
    [HttpPost("refresh")]
    [AllowAnonymous]
    [RequireCsrfHeader]
    [EnableRateLimiting(RateLimitingOptions.RefreshPolicy)]
    public async Task<IActionResult> Refresh(CancellationToken ct) =>
        (await mediator.Send(new RefreshSessionCommand(RefreshCookie.Read(Request)), ct)).ToAuthResponse(this, clearCookieOnFailure: true);

    /// <summary>POST /api/v1/auth/logout — revokes the refresh token and clears the cookie. Always 204.</summary>
    [HttpPost("logout")]
    [AllowAnonymous]
    [RequireCsrfHeader]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        var result = await mediator.Send(new LogoutCommand(RefreshCookie.Read(Request)), ct);
        RefreshCookie.Delete(Response);
        return result.ToActionResult(this);
    }

    /// <summary>
    /// POST /api/v1/auth/change-password — needs the current password; ends every other session. Answers like login: a new
    /// access token, and a new refresh cookie in place of the old one.
    /// </summary>
    [HttpPost("change-password")]
    [Authorize]
    [EnableRateLimiting(RateLimitingOptions.CredentialsPolicy)]
    public async Task<IActionResult> ChangePassword(ChangePasswordCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToAuthResponse(this);

    /// <summary>
    /// POST /api/v1/auth/invite/open — who invites whom to what. The token is in the body, never in an address: addresses end up
    /// in logs. Any link that doesn't work gets the same 404 auth.link_not_valid, here and below.
    /// </summary>
    [HttpPost("invite/open")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingOptions.CredentialsPolicy)]
    public async Task<IActionResult> OpenInvite(OpenInviteQuery body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToActionResult(this);

    /// <summary>POST /api/v1/auth/invite/accept — joins and signs in. Works when registration is closed.</summary>
    [HttpPost("invite/accept")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingOptions.CredentialsPolicy)]
    public async Task<IActionResult> AcceptInvite(AcceptInviteCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToAuthResponse(this);

    /// <summary>POST /api/v1/auth/reset/open — whose password it is.</summary>
    [HttpPost("reset/open")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingOptions.CredentialsPolicy)]
    public async Task<IActionResult> OpenReset(OpenResetQuery body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToActionResult(this);

    /// <summary>POST /api/v1/auth/reset — sets another password, ends every session and signs in.</summary>
    [HttpPost("reset")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingOptions.CredentialsPolicy)]
    public async Task<IActionResult> Reset(ResetPasswordCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToAuthResponse(this);

    /// <summary>PUT /api/v1/auth/me — the signed-in user's own name.</summary>
    [HttpPut("me")]
    [Authorize]
    public async Task<IActionResult> UpdateMe(UpdateProfileCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToActionResult(this);

    /// <summary>POST /api/v1/auth/me/welcome — the introduction (1) was seen, or "Getting started" (2) is finished or hidden.</summary>
    [HttpPost("me/welcome")]
    [Authorize]
    public async Task<IActionResult> FinishWelcome(FinishWelcomeCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToActionResult(this);

    /// <summary>GET /api/v1/auth/me — the signed-in user, their account and its modules.</summary>
    [HttpGet("me")]
    [Authorize]
    public async Task<IActionResult> Me(CancellationToken ct) =>
        (await mediator.Send(new GetMeQuery(), ct)).ToActionResult(this);
}

public sealed record RegisterRequest(string Email, string Password, string Name, string AccountName);

public sealed record LoginRequest(string Email, string Password);

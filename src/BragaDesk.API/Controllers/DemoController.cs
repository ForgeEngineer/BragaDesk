using BragaDesk.API.Common;
using BragaDesk.API.Options;
using BragaDesk.API.Security;
using BragaDesk.Application.Features.Demo;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BragaDesk.API.Controllers;

/// <summary>The two buttons of the public demo. Without the demo both are 404.</summary>
[ApiController]
[Route("api/v1/demo")]
public sealed class DemoController(IMediator mediator) : ControllerBase
{
    /// <summary>POST /api/v1/demo/look-around — an account with invented data for this visitor only, signed in at once.</summary>
    [HttpPost("look-around")]
    [AllowAnonymous]
    [RequireCsrfHeader]
    [EnableRateLimiting(DemoOptions.LookAroundPolicy)]
    public async Task<IActionResult> LookAround(LookAroundCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToAuthResponse(this);

    /// <summary>POST /api/v1/demo/register — an account of their own for some days.</summary>
    [HttpPost("register")]
    [AllowAnonymous]
    [RequireCsrfHeader]
    [EnableRateLimiting(DemoOptions.RegisterPolicy)]
    public async Task<IActionResult> Register(CreateDemoAccountCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToAuthResponse(this);
}

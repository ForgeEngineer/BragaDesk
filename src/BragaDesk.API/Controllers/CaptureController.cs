using BragaDesk.API.Common;
using BragaDesk.API.Options;
using BragaDesk.Application.Features.Ai;
using BragaDesk.Application.Features.Capture;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BragaDesk.API.Controllers;

/// <summary>"What happened?": a text becomes a proposal, and only what the user approves is saved.</summary>
[ApiController]
[Authorize]
[Route("api/v1/capture")]
public sealed class CaptureController(IMediator mediator) : ControllerBase
{
    /// <summary>POST /api/v1/capture/propose — saves nothing. 409 ai_*, 503 ai_failed.</summary>
    [HttpPost("propose")]
    [EnableRateLimiting(RateLimitingOptions.AiPolicy)]
    public async Task<IActionResult> Propose(ProposeCaptureCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToActionResult(this);

    /// <summary>POST /api/v1/capture/confirm — everything or nothing.</summary>
    [HttpPost("confirm")]
    public async Task<IActionResult> Confirm(ConfirmCaptureCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToActionResult(this);

    /// <summary>GET /api/v1/capture/deals?companyId=&amp;personId= — their open deals.</summary>
    [HttpGet("deals")]
    public async Task<IActionResult> Deals([FromQuery] Guid? companyId, [FromQuery] Guid? personId, CancellationToken ct) =>
        (await mediator.Send(new GetCaptureDealsQuery(companyId, personId), ct)).ToActionResult(this);
}

[ApiController]
[Authorize]
[Route("api/v1/ai")]
public sealed class AiController(IMediator mediator) : ControllerBase
{
    /// <summary>GET /api/v1/ai/status — whether the AI can be used now, and what it cost.</summary>
    [HttpGet("status")]
    public async Task<IActionResult> Status(CancellationToken ct) => (await mediator.Send(new GetAiStatusQuery(), ct)).ToActionResult(this);
}

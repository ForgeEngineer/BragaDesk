using BragaDesk.API.Common;
using BragaDesk.API.Options;
using BragaDesk.Application.Features.Email;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BragaDesk.API.Controllers;

/// <summary>
/// Emails to one contact at a time, each because someone pressed Send. A refused or lost email is a 200 whose <c>status</c> says
/// so; an error means nothing was sent.
/// </summary>
[ApiController]
[Authorize]
[Route("api/v1/emails")]
public sealed class EmailsController(IMediator mediator) : ControllerBase
{
    /// <summary>GET /api/v1/emails/compose?companyId=&amp;personId=&amp;answersId= — what is shown before sending. 409 mailbox_not_connected, do_not_contact.</summary>
    [HttpGet("compose")]
    public async Task<IActionResult> Compose([FromQuery] Guid? companyId, [FromQuery] Guid? personId, [FromQuery] Guid? answersId, CancellationToken ct) =>
        (await mediator.Send(new ComposeEmailQuery(companyId, personId, answersId), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/emails — the same key never sends twice. 409 emailed_recently (with <c>when</c>, <c>seen</c> and <c>team</c>), daily_email_limit…</summary>
    [HttpPost]
    [EnableRateLimiting(RateLimitingOptions.MailPolicy)]
    public async Task<IActionResult> Send(SendEmailCommand body, CancellationToken ct) => (await mediator.Send(body, ct)).ToActionResult(this);

    /// <summary>GET /api/v1/emails/by-key/{key} — how it went. 404: it was never sent.</summary>
    [HttpGet("by-key/{key:guid}")]
    public async Task<IActionResult> ByKey(Guid key, CancellationToken ct) => (await mediator.Send(new GetEmailByKeyQuery(key), ct)).ToActionResult(this);

    /// <summary>GET /api/v1/emails/unknown — the user's messages nobody knows the outcome of.</summary>
    [HttpGet("unknown")]
    public async Task<IActionResult> Unknown(CancellationToken ct) => (await mediator.Send(new GetUnknownEmailsQuery(), ct)).ToActionResult(this);

    /// <summary>GET /api/v1/emails/{id} — the full text ("Show message").</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Text(Guid id, CancellationToken ct) => (await mediator.Send(new GetEmailTextQuery(id), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/emails/{id}/was-sent — "It was sent". 409 email_not_unknown.</summary>
    [HttpPost("{id:guid}/was-sent")]
    public async Task<IActionResult> WasSent(Guid id, CancellationToken ct) => (await mediator.Send(new ConfirmEmailSentCommand(id), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/emails/{id}/send-again — "Send again", with a new key. 409 email_not_unknown.</summary>
    [HttpPost("{id:guid}/send-again")]
    [EnableRateLimiting(RateLimitingOptions.MailPolicy)]
    public async Task<IActionResult> SendAgain(Guid id, SendAgainRequest body, CancellationToken ct) =>
        (await mediator.Send(new SendEmailAgainCommand(id, body.Key, body.SeenContact), ct)).ToActionResult(this);
}

public sealed record SendAgainRequest(Guid Key, string? SeenContact = null);

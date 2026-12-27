using BragaDesk.API.Common;
using BragaDesk.Application.Features.Messages;
using BragaDesk.Application.Features.Team;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BragaDesk.API.Controllers;

/// <summary>What every message needs, however it leaves. Sending one is <see cref="EmailsController"/>.</summary>
[ApiController]
[Authorize]
[Route("api/v1/messages")]
public sealed class MessagesController(IMediator mediator) : ControllerBase
{
    /// <summary>GET /api/v1/messages/context?companyId=&amp;personId=&amp;answersId= — the footer, the observation and what is empty. 409 do_not_contact.</summary>
    [HttpGet("context")]
    public async Task<IActionResult> Context([FromQuery] Guid? companyId, [FromQuery] Guid? personId, [FromQuery] Guid? answersId, CancellationToken ct) =>
        (await mediator.Send(new GetMessageContextQuery(companyId, personId, answersId), ct)).ToActionResult(this);

    /// <summary>GET /api/v1/messages/contact-check?companyId=&amp;personId=&amp;answersId= — did a teammate just contact them? Before writing or calling.</summary>
    [HttpGet("contact-check")]
    public async Task<IActionResult> ContactCheck([FromQuery] CheckContactQuery query, CancellationToken ct) => (await mediator.Send(query, ct)).ToActionResult(this);

    /// <summary>
    /// POST /api/v1/messages/check — before copying it or opening it in a mail app; the answer is the complete text. 409
    /// message_incomplete (with <c>missing</c>), observation_old, observation_used, words_to_avoid (with <c>words</c>), emailed_recently (about teammates only, with <c>seen</c>),
    /// do_not_contact, footer_changed.
    /// </summary>
    [HttpPost("check")]
    public async Task<IActionResult> Check(CheckMessageQuery body, CancellationToken ct) => (await mediator.Send(body, ct)).ToActionResult(this);
}

public sealed record ObservationRequest(string? Text);

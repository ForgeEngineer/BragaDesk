using BragaDesk.API.Common;
using BragaDesk.Application.Features.Today;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BragaDesk.API.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/today")]
public sealed class TodayController(IMediator mediator) : ControllerBase
{
    /// <summary>GET /api/v1/today?take=10&amp;moreNewContacts=0 — the whole page in one call.</summary>
    [HttpGet]
    public async Task<IActionResult> Get([FromQuery] GetTodayQuery query, CancellationToken ct) =>
        (await mediator.Send(query, ct)).ToActionResult(this);

    /// <summary>GET /api/v1/today/count — the number in the menu.</summary>
    [HttpGet("count")]
    public async Task<IActionResult> GetCount(CancellationToken ct) =>
        (await mediator.Send(new GetTodayCountQuery(), ct)).ToActionResult(this);

    /// <summary>PUT /api/v1/today/view — "Mine" or "Everybody", remembered for the user.</summary>
    [HttpPut("view")]
    public async Task<IActionResult> ChooseView(ChooseTodayViewCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToActionResult(this);

    /// <summary>GET /api/v1/today/getting-started — which first steps are really done.</summary>
    [HttpGet("getting-started")]
    public async Task<IActionResult> GetGettingStarted(CancellationToken ct) =>
        (await mediator.Send(new GetGettingStartedQuery(), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/today/snooze — a company or a person off the list until a day; their due tasks move with them.</summary>
    [HttpPost("snooze")]
    public async Task<IActionResult> Snooze(SnoozeCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToActionResult(this);

    /// <summary>POST /api/v1/today/end-snooze — undo.</summary>
    [HttpPost("end-snooze")]
    public async Task<IActionResult> EndSnooze(EndSnoozeCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToActionResult(this);

    /// <summary>POST /api/v1/today/no-reply-needed — their messages, up to the last one shown, need no answer. Sends nothing.</summary>
    [HttpPost("no-reply-needed")]
    public async Task<IActionResult> NoReplyNeeded(NoReplyNeededCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToActionResult(this);

    /// <summary>POST /api/v1/today/undo-no-reply-needed — the same messages wait again.</summary>
    [HttpPost("undo-no-reply-needed")]
    public async Task<IActionResult> UndoNoReplyNeeded(UndoNoReplyNeededCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToActionResult(this);

    /// <summary>POST /api/v1/today/skip — a suggested new contact, not again for 30 days.</summary>
    [HttpPost("skip")]
    public async Task<IActionResult> Skip(SkipNewContactCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToActionResult(this);
}

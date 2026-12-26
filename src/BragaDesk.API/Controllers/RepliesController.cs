using BragaDesk.API.Common;
using BragaDesk.Application.Features.Replies;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BragaDesk.API.Controllers;

/// <summary>Messages found in the signed-in user's own mailbox. Nobody else can read them, not even in the same account.</summary>
[ApiController]
[Authorize]
[Route("api/v1/replies")]
public sealed class RepliesController(IMediator mediator) : ControllerBase
{
    /// <summary>GET /api/v1/replies/news — not seen yet, or waiting for a decision; newest first.</summary>
    [HttpGet("news")]
    public async Task<IActionResult> News(CancellationToken ct) => (await mediator.Send(new GetReplyNewsQuery(), ct)).ToActionResult(this);

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct) => (await mediator.Send(new GetReplyQuery(id), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/replies/{id}/seen</summary>
    [HttpPost("{id:guid}/seen")]
    public async Task<IActionResult> See(Guid id, CancellationToken ct) => (await mediator.Send(new SeeReplyCommand(id), ct)).ToActionResult(this);

    /// <summary>PUT /api/v1/replies/{id}/contact — who it is from, when several contacts have the address. 409 already_answered.</summary>
    [HttpPut("{id:guid}/contact")]
    public async Task<IActionResult> SetContact(Guid id, ReplyContactRequest body, CancellationToken ct) =>
        (await mediator.Send(new SetReplyContactCommand(id, body.CompanyId, body.PersonId), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/replies/{id}/person — "Add this person"; without a name "Not now". 409 already_answered.</summary>
    [HttpPost("{id:guid}/person")]
    public async Task<IActionResult> AddPerson(Guid id, ReplyPersonRequest body, CancellationToken ct) =>
        (await mediator.Send(new AddReplyPersonCommand(id, body.Name), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/replies/{id}/stop-writing — the answer to an unclear "no thanks". 409 already_answered.</summary>
    [HttpPost("{id:guid}/stop-writing")]
    public async Task<IActionResult> StopWriting(Guid id, StopWritingRequest body, CancellationToken ct) =>
        (await mediator.Send(new AnswerStopWritingCommand(id, body.Stop), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/replies/{id}/undo-opt-out — they may be contacted again. 409 already_answered.</summary>
    [HttpPost("{id:guid}/undo-opt-out")]
    public async Task<IActionResult> UndoOptOut(Guid id, CancellationToken ct) => (await mediator.Send(new UndoReplyOptOutCommand(id), ct)).ToActionResult(this);
}

public sealed record ReplyContactRequest(Guid? CompanyId, Guid? PersonId);

public sealed record ReplyPersonRequest(string? Name);

public sealed record StopWritingRequest(bool Stop);

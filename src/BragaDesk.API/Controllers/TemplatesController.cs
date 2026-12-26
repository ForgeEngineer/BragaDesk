using BragaDesk.API.Common;
using BragaDesk.API.Options;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Templates;
using BragaDesk.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BragaDesk.API.Controllers;

/// <summary>Message templates. The app fills them in; sending is a step of its own (<see cref="EmailsController"/>).</summary>
[ApiController]
[Authorize]
[Route("api/v1/templates")]
public sealed class TemplatesController(IMediator mediator) : ControllerBase
{
    /// <summary>GET /api/v1/templates?channel= — emails first, then by name.</summary>
    [HttpGet]
    public async Task<IActionResult> GetTemplates([FromQuery] PaginationRequest paging, [FromQuery] MessageChannel? channel, CancellationToken ct) =>
        (await mediator.Send(new GetTemplatesQuery(paging, channel), ct)).ToActionResult(this);

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct) =>
        (await mediator.Send(new GetTemplateByIdQuery(id), ct)).ToActionResult(this);

    /// <summary>GET /api/v1/templates/{id}/message?companyId=&amp;personId= — filled in for them. 409 do_not_contact.</summary>
    [HttpGet("{id:guid}/message")]
    public async Task<IActionResult> Fill(Guid id, [FromQuery] Guid? companyId, [FromQuery] Guid? personId, CancellationToken ct) =>
        (await mediator.Send(new FillTemplateQuery(id, companyId, personId), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/templates/{id}/draft — written by the AI from the template; nothing is sent. 409 template_as_written, ai_*, 503 ai_failed.</summary>
    [HttpPost("{id:guid}/draft")]
    [EnableRateLimiting(RateLimitingOptions.AiPolicy)]
    public async Task<IActionResult> Draft(Guid id, DraftRequest body, CancellationToken ct) =>
        (await mediator.Send(new DraftMessageCommand(id, body.CompanyId, body.PersonId, body.Instruction), ct)).ToActionResult(this);

    [HttpPost]
    public async Task<IActionResult> Create(CreateTemplateCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToCreatedResult(this, t => $"/api/v1/templates/{t.Id}");

    /// <summary>POST /api/v1/templates/starters — 409 templates_exist unless the account has none.</summary>
    [HttpPost("starters")]
    public async Task<IActionResult> AddStarters(CancellationToken ct) =>
        (await mediator.Send(new AddStarterTemplatesCommand(), ct)).ToCreatedResult(this, _ => "/api/v1/templates");

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, TemplateRequest body, CancellationToken ct) =>
        (await mediator.Send(new UpdateTemplateCommand(id, body.Name, body.Channel, body.Subject, body.Body, body.UseAsWritten), ct)).ToActionResult(this);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) =>
        (await mediator.Send(new DeleteTemplateCommand(id), ct)).ToActionResult(this);
}

public sealed record DraftRequest(Guid? CompanyId, Guid? PersonId, string? Instruction);

public sealed record TemplateRequest(string? Name, MessageChannel Channel, string? Subject, string? Body, bool? UseAsWritten = null);

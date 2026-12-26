using BragaDesk.API.Common;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Deals;
using BragaDesk.Application.Features.Deals.Commands;
using BragaDesk.Application.Features.Deals.Queries;
using BragaDesk.Domain.Enums;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BragaDesk.API.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/deals")]
public sealed class DealsController(IMediator mediator) : ControllerBase
{
    /// <summary>GET /api/v1/deals?stage=&amp;open=&amp;companyId=&amp;personId=&amp;hasNextStep=&amp;sortBy=updatedUtc|expiresOn|value</summary>
    [HttpGet]
    public async Task<IActionResult> GetDeals([FromQuery] PaginationRequest paging, [FromQuery] DealListFilter filter, CancellationToken ct) =>
        (await mediator.Send(new GetDealsQuery(paging, filter), ct)).ToActionResult(this);

    /// <summary>
    /// GET /api/v1/deals/board?pageSize=20 — each stage with its count, total and first cards (Won: the last 30 days; never Lost).
    /// "Show more" in one column: ?stage=2&amp;page=2&amp;pageSize=20.
    /// </summary>
    [HttpGet("board")]
    public async Task<IActionResult> GetBoard([FromQuery] GetDealBoardQuery query, CancellationToken ct) =>
        (await mediator.Send(query, ct)).ToActionResult(this);

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct) =>
        (await mediator.Send(new GetDealByIdQuery(id), ct)).ToActionResult(this);

    [HttpPost]
    public async Task<IActionResult> Create(CreateDealCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToCreatedResult(this, d => $"/api/v1/deals/{d.Id}");

    /// <summary>PUT /api/v1/deals/{id} — title, value, expiresOn, expectedCloseOn, proposalUrl (null clears), companyId and personId (both absent: unchanged).</summary>
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpdateDealRequest body, CancellationToken ct) =>
        (await mediator.Send(new UpdateDealCommand(id, body.Title, body.Value, body.ExpiresOn, body.ExpectedCloseOn, body.ProposalUrl, body.CompanyId, body.PersonId), ct)).ToActionResult(this);

    [HttpPut("{id:guid}/stage")]
    public async Task<IActionResult> MoveStage(Guid id, StageRequest body, CancellationToken ct) =>
        (await mediator.Send(new MoveDealStageCommand(id, body.Stage), ct)).ToActionResult(this);

    [HttpPost("{id:guid}/won")]
    public async Task<IActionResult> MarkWon(Guid id, CancellationToken ct) =>
        (await mediator.Send(new MarkDealWonCommand(id), ct)).ToActionResult(this);

    [HttpPost("{id:guid}/lost")]
    public async Task<IActionResult> MarkLost(Guid id, LostRequest body, CancellationToken ct) =>
        (await mediator.Send(new MarkDealLostCommand(id, body.Reason), ct)).ToActionResult(this);

    [HttpPost("{id:guid}/reopen")]
    public async Task<IActionResult> Reopen(Guid id, StageRequest body, CancellationToken ct) =>
        (await mediator.Send(new ReopenDealCommand(id, body.Stage), ct)).ToActionResult(this);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) =>
        (await mediator.Send(new DeleteDealCommand(id), ct)).ToActionResult(this);
}

public sealed record UpdateDealRequest(
    string? Title,
    decimal? Value,
    DateOnly? ExpiresOn,
    DateOnly? ExpectedCloseOn,
    string? ProposalUrl = null,
    Guid? CompanyId = null,
    Guid? PersonId = null);

public sealed record StageRequest(DealStage Stage);

public sealed record LostRequest(string? Reason);

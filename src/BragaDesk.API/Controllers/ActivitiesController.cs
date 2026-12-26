using BragaDesk.API.Common;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Activities;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BragaDesk.API.Controllers;

/// <summary>Activities are append-only: list, log, delete. No edit.</summary>
[ApiController]
[Authorize]
[Route("api/v1/activities")]
public sealed class ActivitiesController(IMediator mediator) : ControllerBase
{
    /// <summary>GET /api/v1/activities?companyId=&amp;personId=&amp;dealId=&amp;type=&amp;direction=&amp;imported=false&amp;fromDate=&amp;toDate=&amp;from=&amp;to= — newest first.</summary>
    [HttpGet]
    public async Task<IActionResult> GetActivities([FromQuery] PaginationRequest paging, [FromQuery] ActivityListFilter filter, CancellationToken ct) =>
        (await mediator.Send(new GetActivitiesQuery(paging, filter), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/activities — 409 do_not_contact for an outbound activity to a Do Not Contact contact.</summary>
    [HttpPost]
    public async Task<IActionResult> Log(LogActivityCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToCreatedResult(this, a => $"/api/v1/activities/{a.Id}");

    /// <summary>
    /// POST /api/v1/activities/with-follow-up — the activity and its follow-up task, both or neither. Due today + the
    /// account's FollowUpCadenceDays unless followUpOn is given.
    /// </summary>
    [HttpPost("with-follow-up")]
    public async Task<IActionResult> LogWithFollowUp(LogActivityWithFollowUpCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToCreatedResult(this, r => $"/api/v1/activities/{r.Activity.Id}");

    /// <summary>
    /// POST /api/v1/activities/opt-out — they asked not to be contacted: logs it, sets Do Not Contact and closes their open
    /// follow-up reminders, all or nothing.
    /// </summary>
    [HttpPost("opt-out")]
    public async Task<IActionResult> LogOptOut(LogOptOutCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToCreatedResult(this, r => $"/api/v1/activities/{r.Activity.Id}");

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) =>
        (await mediator.Send(new DeleteActivityCommand(id), ct)).ToActionResult(this);
}

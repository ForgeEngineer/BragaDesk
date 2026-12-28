using BragaDesk.API.Common;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Tasks;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BragaDesk.API.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/tasks")]
public sealed class TasksController(IMediator mediator) : ControllerBase
{
    /// <summary>GET /api/v1/tasks?done=&amp;dueFrom=&amp;dueTo=&amp;overdue=true&amp;companyId=&amp;related=true&amp;personId=&amp;dealId=&amp;assignedTo= — by due date, none last.</summary>
    [HttpGet]
    public async Task<IActionResult> GetTasks([FromQuery] PaginationRequest paging, [FromQuery] TaskListFilter filter, CancellationToken ct) =>
        (await mediator.Send(new GetTasksQuery(paging, filter), ct)).ToActionResult(this);

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct) =>
        (await mediator.Send(new GetTaskByIdQuery(id), ct)).ToActionResult(this);

    [HttpPost]
    public async Task<IActionResult> Create(CreateTaskCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToCreatedResult(this, t => $"/api/v1/tasks/{t.Id}");

    [HttpPut("{id:guid}/title")]
    public async Task<IActionResult> Rename(Guid id, RenameTaskRequest body, CancellationToken ct) =>
        (await mediator.Send(new RenameTaskCommand(id, body.Title), ct)).ToActionResult(this);

    /// <summary>PUT /api/v1/tasks/{id}/assigned-to — gives it to someone on the team. 404 for anybody else, 409 task_completed.</summary>
    [HttpPut("{id:guid}/assigned-to")]
    public async Task<IActionResult> Assign(Guid id, AssignTaskRequest body, CancellationToken ct) =>
        (await mediator.Send(new AssignTaskCommand(id, body.UserId), ct)).ToActionResult(this);

    /// <summary>PUT /api/v1/tasks/{id}/due-on — reschedule or snooze; null removes the date. 409 task_completed when done.</summary>
    [HttpPut("{id:guid}/due-on")]
    public async Task<IActionResult> Reschedule(Guid id, RescheduleTaskRequest body, CancellationToken ct) =>
        (await mediator.Send(new RescheduleTaskCommand(id, body.DueOn), ct)).ToActionResult(this);

    [HttpPost("{id:guid}/complete")]
    public async Task<IActionResult> Complete(Guid id, CancellationToken ct) =>
        (await mediator.Send(new CompleteTaskCommand(id), ct)).ToActionResult(this);

    [HttpPost("{id:guid}/reopen")]
    public async Task<IActionResult> Reopen(Guid id, CancellationToken ct) =>
        (await mediator.Send(new ReopenTaskCommand(id), ct)).ToActionResult(this);

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) =>
        (await mediator.Send(new DeleteTaskCommand(id), ct)).ToActionResult(this);
}

public sealed record RenameTaskRequest(string? Title);

public sealed record RescheduleTaskRequest(DateOnly? DueOn);

public sealed record AssignTaskRequest(Guid UserId);

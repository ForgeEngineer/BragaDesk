using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Time;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Tasks;

// ---- Queries ----------------------------------------------------------------------------------------------------

/// <summary>Paged tasks, by due date (none last). Search matches the title.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetTasksQuery(PaginationRequest Paging, TaskListFilter? Filter = null)
    : IRequest<Result<PagedResult<TaskDto>>>, IPagedQuery;

public sealed class GetTasksQueryValidator : PagedQueryValidator<GetTasksQuery>
{
    public GetTasksQueryValidator()
        : base(TaskSortFields.All)
    {
        RuleFor(q => q.Filter!.DueTo)
            .Must((q, dueTo) => dueTo >= q.Filter!.DueFrom)
            .When(q => q.Filter?.DueFrom is not null && q.Filter.DueTo is not null)
            .WithMessage("dueTo must not be before dueFrom.")
            .OverridePropertyName("dueTo");
    }
}

public sealed class GetTasksQueryHandler(
    ITenantContext tenant,
    ITaskRepository tasks,
    IAccountRepository accounts,
    IClock clock) : IRequestHandler<GetTasksQuery, Result<PagedResult<TaskDto>>>
{
    public async Task<Result<PagedResult<TaskDto>>> Handle(GetTasksQuery request, CancellationToken cancellationToken)
    {
        var filter = request.Filter ?? new TaskListFilter();

        DateOnly? overdueBefore = null;
        if (filter.Overdue)
        {
            // "Overdue" is relative to the account's own calendar, not UTC's.
            if (tenant.AccountId is not { } accountId
                || await accounts.GetTimeZoneIdAsync(accountId, cancellationToken) is not { } timeZoneId)
            {
                return PagedResult<TaskDto>.Empty(request.Paging);
            }

            overdueBefore = clock.TodayIn(timeZoneId);
        }

        return await tasks.GetPagedAsync(filter, overdueBefore, request.Paging, cancellationToken);
    }
}

[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetTaskByIdQuery(Guid Id) : IRequest<Result<TaskDto>>;

public sealed class GetTaskByIdQueryHandler(ITaskRepository tasks) : IRequestHandler<GetTaskByIdQuery, Result<TaskDto>>
{
    public async Task<Result<TaskDto>> Handle(GetTaskByIdQuery request, CancellationToken cancellationToken) =>
        await tasks.GetDtoAsync(request.Id, cancellationToken) is { } task ? task : CrmErrors.TaskNotFound;
}

// ---- Create -----------------------------------------------------------------------------------------------------

/// <summary>Creates a task. Links are optional (a personal task has none); each one given is ownership-checked.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record CreateTaskCommand(
    string? Title,
    DateOnly? DueOn = null,
    Guid? CompanyId = null,
    Guid? PersonId = null,
    Guid? DealId = null,
    Guid? AssignedToUserId = null) : IRequest<Result<TaskDto>>, IMutatingCommand;

public sealed class CreateTaskCommandValidator : AbstractValidator<CreateTaskCommand>
{
    public CreateTaskCommandValidator()
    {
        RuleFor(t => t.Title).RequiredText(TaskItem.TitleMaxLength);
        RuleFor(t => t.CompanyId).OptionalId();
        RuleFor(t => t.PersonId).OptionalId();
        RuleFor(t => t.DealId).OptionalId();
        RuleFor(t => t.AssignedToUserId).OptionalId();
    }
}

public sealed class CreateTaskCommandHandler(
    ITenantContext tenant,
    ITaskRepository tasks,
    ICompanyRepository companies,
    IPersonRepository people,
    IDealRepository deals,
    ITeamStore team,
    IUnitOfWork uow) : IRequestHandler<CreateTaskCommand, Result<TaskDto>>
{
    public async Task<Result<TaskDto>> Handle(CreateTaskCommand request, CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId)
        {
            return CrmErrors.NoAccount;
        }

        if (request.CompanyId is { } companyId && !await companies.ExistsAsync(companyId, cancellationToken))
        {
            return CrmErrors.CompanyNotFound;
        }

        if (request.PersonId is { } personId && !await people.ExistsAsync(personId, cancellationToken))
        {
            return CrmErrors.PersonNotFound;
        }

        if (request.DealId is { } dealId && await deals.GetAsync(dealId, cancellationToken) is null)
        {
            return CrmErrors.DealNotFound;
        }

        if (request.AssignedToUserId is { } userId && !await team.IsMemberAsync(userId, cancellationToken))
        {
            return CrmErrors.UserNotFound;
        }

        var task = TaskItem.Create(
            accountId, request.Title!, request.DueOn, request.CompanyId, request.PersonId, request.DealId, byUserId: tenant.UserId);
        if (request.AssignedToUserId is { } whose)
        {
            task.AssignTo(whose);
        }

        tasks.Add(task);
        await uow.SaveChangesAsync(cancellationToken);
        return (await tasks.GetDtoAsync(task.Id, cancellationToken))!;
    }
}

// ---- Edit -------------------------------------------------------------------------------------------------------

[RequiresModule(AccountModules.CustomerManagement)]
public sealed record RenameTaskCommand(Guid Id, string? Title) : IRequest<Result<TaskDto>>, IMutatingCommand;

public sealed class RenameTaskCommandValidator : AbstractValidator<RenameTaskCommand>
{
    public RenameTaskCommandValidator() => RuleFor(t => t.Title).RequiredText(TaskItem.TitleMaxLength);
}

public sealed class RenameTaskCommandHandler(ITaskRepository tasks, IUnitOfWork uow)
    : IRequestHandler<RenameTaskCommand, Result<TaskDto>>
{
    public async Task<Result<TaskDto>> Handle(RenameTaskCommand request, CancellationToken cancellationToken)
    {
        if (await tasks.GetAsync(request.Id, cancellationToken) is not { } task)
        {
            return CrmErrors.TaskNotFound;
        }

        task.Rename(request.Title!);
        await uow.SaveChangesAsync(cancellationToken);
        return (await tasks.GetDtoAsync(task.Id, cancellationToken))!;
    }
}

/// <summary>Gives the task to someone on the team, or takes it back. A done task is 409 <c>task_completed</c>.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record AssignTaskCommand(Guid Id, Guid UserId) : IRequest<Result<TaskDto>>, IMutatingCommand;

public sealed class AssignTaskCommandHandler(ITaskRepository tasks, ITeamStore team, IUnitOfWork uow) : IRequestHandler<AssignTaskCommand, Result<TaskDto>>
{
    public async Task<Result<TaskDto>> Handle(AssignTaskCommand request, CancellationToken cancellationToken)
    {
        if (await tasks.GetAsync(request.Id, cancellationToken) is not { } task)
        {
            return CrmErrors.TaskNotFound;
        }

        if (!await team.IsMemberAsync(request.UserId, cancellationToken))
        {
            return CrmErrors.UserNotFound;
        }

        if (task.IsCompleted)
        {
            return Error.Conflict(ErrorCodes.TaskCompleted, "This task is done. Reopen it first.");
        }

        task.AssignTo(request.UserId);
        await uow.SaveChangesAsync(cancellationToken);
        return (await tasks.GetDtoAsync(task.Id, cancellationToken))!;
    }
}

/// <summary>Moves the due date (also snooze); null removes it. A done task is 409 <c>task_completed</c>.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record RescheduleTaskCommand(Guid Id, DateOnly? DueOn) : IRequest<Result<TaskDto>>, IMutatingCommand;

public sealed class RescheduleTaskCommandHandler(ITaskRepository tasks, IUnitOfWork uow)
    : IRequestHandler<RescheduleTaskCommand, Result<TaskDto>>
{
    public async Task<Result<TaskDto>> Handle(RescheduleTaskCommand request, CancellationToken cancellationToken)
    {
        if (await tasks.GetAsync(request.Id, cancellationToken) is not { } task)
        {
            return CrmErrors.TaskNotFound;
        }

        if (task.IsCompleted)
        {
            return Error.Conflict(ErrorCodes.TaskCompleted, "This task is done. Reopen it first.");
        }

        task.Reschedule(request.DueOn);
        await uow.SaveChangesAsync(cancellationToken);
        return (await tasks.GetDtoAsync(task.Id, cancellationToken))!;
    }
}

/// <summary>Marks the task done. Completing a done task changes nothing (the first time is kept).</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record CompleteTaskCommand(Guid Id) : IRequest<Result<TaskDto>>, IMutatingCommand;

public sealed class CompleteTaskCommandHandler(ITenantContext tenant, ITaskRepository tasks, IClock clock, IUnitOfWork uow)
    : IRequestHandler<CompleteTaskCommand, Result<TaskDto>>
{
    public async Task<Result<TaskDto>> Handle(CompleteTaskCommand request, CancellationToken cancellationToken)
    {
        if (await tasks.GetAsync(request.Id, cancellationToken) is not { } task)
        {
            return CrmErrors.TaskNotFound;
        }

        task.Complete(clock.UtcNow, tenant.UserId);
        await uow.SaveChangesAsync(cancellationToken);
        return (await tasks.GetDtoAsync(task.Id, cancellationToken))!;
    }
}

[RequiresModule(AccountModules.CustomerManagement)]
public sealed record ReopenTaskCommand(Guid Id) : IRequest<Result<TaskDto>>, IMutatingCommand;

public sealed class ReopenTaskCommandHandler(ITaskRepository tasks, ITeamStore team, IUnitOfWork uow)
    : IRequestHandler<ReopenTaskCommand, Result<TaskDto>>
{
    public async Task<Result<TaskDto>> Handle(ReopenTaskCommand request, CancellationToken cancellationToken)
    {
        if (await tasks.GetAsync(request.Id, cancellationToken) is not { } task)
        {
            return CrmErrors.TaskNotFound;
        }

        task.Reopen();
        if (task.AssignedToUserId is { } userId && !await team.IsMemberAsync(userId, cancellationToken))
        {
            task.Unassign(); // they left the team since: it would be on nobody's list
        }

        await uow.SaveChangesAsync(cancellationToken);
        return (await tasks.GetDtoAsync(task.Id, cancellationToken))!;
    }
}

/// <summary>Soft-deletes a task: a member only one they wrote (403 <c>not_yours</c>). One they were given can be done, not deleted.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record DeleteTaskCommand(Guid Id) : IRequest<Result>, IMutatingCommand;

public sealed class DeleteTaskCommandHandler(ITenantContext tenant, IUserAccess access, ITaskRepository tasks, IClock clock, IUnitOfWork uow)
    : IRequestHandler<DeleteTaskCommand, Result>
{
    public async Task<Result> Handle(DeleteTaskCommand request, CancellationToken cancellationToken)
    {
        if (await tasks.GetAsync(request.Id, cancellationToken) is not { } task)
        {
            return CrmErrors.TaskNotFound;
        }

        if ((task.CreatedByUserId is null || task.CreatedByUserId != tenant.UserId) && !await access.IsManagerAsync(tenant, cancellationToken))
        {
            return CrmErrors.NotYours;
        }

        task.MarkDeleted(clock.UtcNow);
        await uow.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

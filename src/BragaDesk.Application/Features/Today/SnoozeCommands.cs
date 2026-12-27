using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Time;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Today;

/// <summary>Until when something is off Today.</summary>
public sealed record SnoozedDto(DateOnly UntilOn);

/// <summary>A task and the day it is (or was) due.</summary>
public sealed record TaskDueOn(Guid Id, DateOnly? DueOn);

/// <summary>
/// Takes a company, or a person without one, off Today until a day. <see cref="Reason"/> is the most important reason the
/// user saw: anything more important, or a newer reply, brings them back early. Their due tasks on the list
/// (<see cref="TaskIds"/>) move to that day too, in the same save. Only for this user: a teammate's list and tasks stay as they are.
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record SnoozeCommand(Guid? CompanyId, Guid? PersonId, TodayReason Reason, DateOnly UntilOn, IReadOnlyList<Guid>? TaskIds = null)
    : IRequest<Result<SnoozedDto>>, IMutatingCommand;

public sealed class SnoozeCommandValidator : AbstractValidator<SnoozeCommand>
{
    public const int MaxTasks = 100;

    public SnoozeCommandValidator()
    {
        SnoozeRules.OneSubject(this, s => (s.CompanyId, s.PersonId));
        RuleFor(s => s.Reason).IsInEnum();
        RuleFor(s => s.TaskIds).Must(ids => ids is null || ids.Count <= MaxTasks).WithMessage($"At most {MaxTasks} tasks.");
    }
}

public sealed class SnoozeCommandHandler(SnoozeStore store, ITaskRepository tasks, IAccountRepository accounts, ITenantContext tenant, IClock clock, IUnitOfWork uow)
    : IRequestHandler<SnoozeCommand, Result<SnoozedDto>>
{
    public async Task<Result<SnoozedDto>> Handle(SnoozeCommand request, CancellationToken cancellationToken)
    {
        if (tenant.UserId is not { } userId || tenant.AccountId is not { } accountId || await accounts.GetTimeZoneIdAsync(accountId, cancellationToken) is not { } zone)
        {
            return CrmErrors.NoAccount;
        }

        if (request.UntilOn <= clock.TodayIn(zone))
        {
            return Error.Validation(new Dictionary<string, string[]> { ["untilOn"] = ["Choose a day after today."] });
        }

        if (await store.CheckAsync(request.CompanyId, request.PersonId, cancellationToken) is { } missing)
        {
            return missing;
        }

        foreach (var id in request.TaskIds ?? [])
        {
            if (await tasks.GetAsync(id, cancellationToken) is not { } task)
            {
                return CrmErrors.TaskNotFound;
            }

            if (!task.IsCompleted && (task.AssignedToUserId ?? userId) == userId)
            {
                task.Reschedule(request.UntilOn);
            }
        }

        await store.SetAsync(accountId, userId, request.CompanyId, request.PersonId, request.Reason, request.UntilOn, cancellationToken);
        await uow.SaveChangesAsync(cancellationToken);
        return new SnoozedDto(request.UntilOn);
    }
}

/// <summary>Undo: back on Today at once, with the tasks due when they were.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record EndSnoozeCommand(Guid? CompanyId, Guid? PersonId, IReadOnlyList<TaskDueOn>? Tasks = null) : IRequest<Result>, IMutatingCommand;

public sealed class EndSnoozeCommandValidator : AbstractValidator<EndSnoozeCommand>
{
    public EndSnoozeCommandValidator()
    {
        SnoozeRules.OneSubject(this, s => (s.CompanyId, s.PersonId));
        RuleFor(s => s.Tasks)
            .Must(tasks => tasks is null || tasks.Count <= SnoozeCommandValidator.MaxTasks)
            .WithMessage($"At most {SnoozeCommandValidator.MaxTasks} tasks.");
    }
}

public sealed class EndSnoozeCommandHandler(
    SnoozeStore store, ITodayRepository today, ITaskRepository tasks, IAccountRepository accounts, ITenantContext tenant, IClock clock, IUnitOfWork uow)
    : IRequestHandler<EndSnoozeCommand, Result>
{
    public async Task<Result> Handle(EndSnoozeCommand request, CancellationToken cancellationToken)
    {
        if (tenant.UserId is not { } userId || tenant.AccountId is not { } accountId || await accounts.GetTimeZoneIdAsync(accountId, cancellationToken) is not { } zone)
        {
            return CrmErrors.NoAccount;
        }

        if (await store.CheckAsync(request.CompanyId, request.PersonId, cancellationToken) is { } missing)
        {
            return missing;
        }

        foreach (var (id, dueOn) in request.Tasks ?? [])
        {
            if (await tasks.GetAsync(id, cancellationToken) is not { } task)
            {
                return CrmErrors.TaskNotFound;
            }

            if (!task.IsCompleted && (task.AssignedToUserId ?? userId) == userId)
            {
                task.Reschedule(dueOn);
            }
        }

        foreach (var snooze in await today.GetSnoozesAsync(request.CompanyId, request.PersonId, userId, cancellationToken))
        {
            snooze.End(clock.TodayIn(zone));
        }

        await uow.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>"Skip for now" on a suggested company: not suggested again for <see cref="AccountDefaults.SkipNewContactDays"/> days.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record SkipNewContactCommand(Guid CompanyId) : IRequest<Result<SnoozedDto>>, IMutatingCommand;

public sealed class SkipNewContactCommandHandler(SnoozeStore store, IAccountRepository accounts, ITenantContext tenant, IClock clock, IUnitOfWork uow)
    : IRequestHandler<SkipNewContactCommand, Result<SnoozedDto>>
{
    public async Task<Result<SnoozedDto>> Handle(SkipNewContactCommand request, CancellationToken cancellationToken)
    {
        if (tenant.UserId is not { } userId || tenant.AccountId is not { } accountId || await accounts.GetTimeZoneIdAsync(accountId, cancellationToken) is not { } zone)
        {
            return CrmErrors.NoAccount;
        }

        if (await store.CheckAsync(request.CompanyId, null, cancellationToken) is { } missing)
        {
            return missing;
        }

        var untilOn = clock.TodayIn(zone).AddDays(AccountDefaults.SkipNewContactDays);
        await store.SetAsync(accountId, userId, request.CompanyId, null, TodayReason.NewContact, untilOn, cancellationToken);
        await uow.SaveChangesAsync(cancellationToken);
        return new SnoozedDto(untilOn);
    }
}

internal static class SnoozeRules
{
    public static void OneSubject<T>(AbstractValidator<T> validator, Func<T, (Guid? CompanyId, Guid? PersonId)> subject) =>
        validator.RuleFor(s => s)
            .Must(s => subject(s) is var (company, person) && company is null != person is null && company != Guid.Empty && person != Guid.Empty)
            .WithMessage("Give a company or a person, not both.")
            .OverridePropertyName("companyId");
}

/// <summary>Checks whose snooze it is, and keeps one per user and company or person. Saves nothing.</summary>
public sealed class SnoozeStore(ITodayRepository today, ICompanyRepository companies, IPersonRepository people, IClock clock)
{
    public async Task<Error?> CheckAsync(Guid? companyId, Guid? personId, CancellationToken ct)
    {
        if (companyId is { } company && !await companies.ExistsAsync(company, ct))
        {
            return CrmErrors.CompanyNotFound;
        }

        return personId is { } person && !await people.ExistsAsync(person, ct) ? CrmErrors.PersonNotFound : null;
    }

    public async Task SetAsync(Guid accountId, Guid userId, Guid? companyId, Guid? personId, TodayReason reason, DateOnly untilOn, CancellationToken ct)
    {
        if ((await today.GetSnoozesAsync(companyId, personId, userId, ct)).FirstOrDefault(s => s.UserId == userId) is { } snooze)
        {
            snooze.Change(reason, untilOn, clock.UtcNow);
        }
        else
        {
            today.Add(Snooze.Create(accountId, companyId, personId, reason, untilOn, clock.UtcNow, userId));
        }
    }
}

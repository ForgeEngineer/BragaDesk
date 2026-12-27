using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Time;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Features.Tasks;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Activities;

// ---- List -------------------------------------------------------------------------------------------------------

/// <summary>Paged activities, newest first. Search matches the summary.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetActivitiesQuery(PaginationRequest Paging, ActivityListFilter? Filter = null)
    : IRequest<Result<PagedResult<ActivityDto>>>, IPagedQuery;

public sealed class GetActivitiesQueryValidator : PagedQueryValidator<GetActivitiesQuery>
{
    public GetActivitiesQueryValidator()
        : base(ActivitySortFields.All)
    {
        RuleFor(q => q.Filter!.Type).IsInEnum().When(q => q.Filter?.Type is not null).OverridePropertyName("type");
        RuleFor(q => q.Filter!.Direction).IsInEnum().When(q => q.Filter?.Direction is not null).OverridePropertyName("direction");
        RuleFor(q => q.Filter!.ToDate)
            .Must((q, to) => to >= q.Filter!.FromDate)
            .When(q => q.Filter?.FromDate is not null && q.Filter.ToDate is not null)
            .WithMessage("toDate must not be before fromDate.")
            .OverridePropertyName("toDate");
        RuleFor(q => q.Filter!.To)
            .Must((q, to) => UtcInstant.From(to) > UtcInstant.From(q.Filter!.From))
            .When(q => q.Filter?.From is not null && q.Filter.To is not null)
            .WithMessage("to must be after from.")
            .OverridePropertyName("to");
    }
}

public sealed class GetActivitiesQueryHandler(IActivityRepository activities, IAccountRepository accounts, ITenantContext tenant)
    : IRequestHandler<GetActivitiesQuery, Result<PagedResult<ActivityDto>>>
{
    public async Task<Result<PagedResult<ActivityDto>>> Handle(GetActivitiesQuery request, CancellationToken cancellationToken)
    {
        var filter = request.Filter ?? new ActivityListFilter();
        filter = filter with { From = UtcInstant.From(filter.From), To = UtcInstant.From(filter.To) };

        if (filter.FromDate is not null || filter.ToDate is not null)
        {
            if (tenant.AccountId is not { } accountId || await accounts.GetTimeZoneIdAsync(accountId, cancellationToken) is not { } zone)
            {
                return CrmErrors.NoAccount;
            }

            // The days become instants; with from/to given as well, both apply.
            DateTime? first = filter.FromDate is { } from ? AccountCalendar.StartOfDay(from, zone) : null;
            DateTime? end = filter.ToDate is { } to && to < DateOnly.MaxValue ? AccountCalendar.StartOfDay(to.AddDays(1), zone) : null;
            filter = filter with
            {
                From = first > filter.From || filter.From is null ? first ?? filter.From : filter.From,
                To = end < filter.To || filter.To is null ? end ?? filter.To : filter.To,
            };
        }

        return await activities.GetPagedAsync(filter, request.Paging, cancellationToken);
    }
}

// ---- Log ----------------------------------------------------------------------------------------------------------

/// <summary>
/// Logs something that happened. Linked to at least one of company, person, deal (each ownership-checked).
/// An OUTBOUND activity to anyone who is effectively Do Not Contact is refused with 409 <c>do_not_contact</c>:
/// the person, their company, the company, or the deal's company/person. Inbound and Internal are always allowed.
/// <see cref="OccurredUtc"/> defaults to now.
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record LogActivityCommand(
    ActivityType Type,
    ActivityDirection Direction,
    string? Summary,
    DateTime? OccurredUtc = null,
    Guid? CompanyId = null,
    Guid? PersonId = null,
    Guid? DealId = null,
    string? UsedObservation = null) : IRequest<Result<ActivityDto>>, IMutatingCommand, IActivityFields;

public sealed class LogActivityCommandValidator : AbstractValidator<LogActivityCommand>
{
    public LogActivityCommandValidator() => ActivityValidation.AddFieldRules(this);
}

public sealed class LogActivityCommandHandler(ActivityBuilder builder, IActivityRepository activities, ITeamStore team, IUnitOfWork uow)
    : IRequestHandler<LogActivityCommand, Result<ActivityDto>>
{
    public async Task<Result<ActivityDto>> Handle(LogActivityCommand request, CancellationToken cancellationToken)
    {
        var built = await builder.BuildAsync(request, cancellationToken);
        if (built.IsFailure)
        {
            return built.Error!;
        }

        await builder.MarkObservationAsync(request, built.Value, cancellationToken);
        activities.Add(built.Value.Activity);
        return await uow.InTransactionAsync<ActivityDto>(async () =>
        {
            await uow.SaveChangesAsync(cancellationToken);
            await team.TakeChargeAsync(built.Value.Activity, cancellationToken);
            return (await activities.GetDtoAsync(built.Value.Activity.Id, cancellationToken))!;
        }, cancellationToken);
    }
}

// ---- Log with a follow-up ----------------------------------------------------------------------------------------

/// <summary>
/// Logs an activity AND creates the follow-up task, in one save: either both exist or neither. The task has the
/// activity's links. Without <see cref="FollowUpOn"/> it is due the account's today + its FollowUpCadenceDays; without
/// <see cref="FollowUpTitle"/> it is "Follow up with {person, else company, else deal}". Nobody who is effectively Do
/// Not Contact gets a follow-up (409 <c>do_not_contact</c>), whatever the direction.
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record LogActivityWithFollowUpCommand(
    ActivityType Type,
    ActivityDirection Direction,
    string? Summary,
    DateTime? OccurredUtc = null,
    Guid? CompanyId = null,
    Guid? PersonId = null,
    Guid? DealId = null,
    string? FollowUpTitle = null,
    DateOnly? FollowUpOn = null,
    string? UsedObservation = null) : IRequest<Result<ActivityWithFollowUpDto>>, IMutatingCommand, IActivityFields;

public sealed record ActivityWithFollowUpDto(ActivityDto Activity, TaskDto FollowUp);

public sealed class LogActivityWithFollowUpCommandValidator : AbstractValidator<LogActivityWithFollowUpCommand>
{
    public LogActivityWithFollowUpCommandValidator()
    {
        ActivityValidation.AddFieldRules(this);
        RuleFor(a => a.FollowUpTitle).OptionalText(TaskItem.TitleMaxLength);
    }
}

public sealed class LogActivityWithFollowUpCommandHandler(
    ActivityBuilder builder,
    IActivityRepository activities,
    ITaskRepository tasks,
    IAccountRepository accounts,
    ITeamStore team,
    IClock clock,
    IUnitOfWork uow) : IRequestHandler<LogActivityWithFollowUpCommand, Result<ActivityWithFollowUpDto>>
{
    public async Task<Result<ActivityWithFollowUpDto>> Handle(LogActivityWithFollowUpCommand request, CancellationToken cancellationToken)
    {
        var built = await builder.BuildAsync(request, cancellationToken);
        if (built.IsFailure)
        {
            return built.Error!;
        }

        var (activity, links) = built.Value;
        if (await builder.ReachesDoNotContactAsync(links, cancellationToken))
        {
            return Error.Conflict(
                ErrorCodes.DoNotContact,
                "This contact is marked Do Not Contact, so a follow-up can't be planned.");
        }

        if (await accounts.GetAsync(activity.AccountId, cancellationToken) is not { } account)
        {
            return CrmErrors.NoAccount;
        }

        var dueOn = request.FollowUpOn ?? clock.TodayIn(account.TimeZoneId).AddDays(account.FollowUpCadenceDays);
        var title = string.IsNullOrWhiteSpace(request.FollowUpTitle) ? SentEmail.FollowUpTitle(links.Person?.Name ?? links.Company?.Name ?? links.Deal?.Title) : request.FollowUpTitle;
        var task = TaskItem.Create(activity.AccountId, title, dueOn, activity.CompanyId, activity.PersonId, activity.DealId, isFollowUp: true, byUserId: activity.ByUserId);

        await builder.MarkObservationAsync(request, built.Value, cancellationToken);
        activities.Add(activity);
        tasks.Add(task);
        return await uow.InTransactionAsync<ActivityWithFollowUpDto>(async () =>
        {
            await uow.SaveChangesAsync(cancellationToken);
            await team.TakeChargeAsync(activity, cancellationToken);
            return new ActivityWithFollowUpDto(
                (await activities.GetDtoAsync(activity.Id, cancellationToken))!,
                (await tasks.GetDtoAsync(task.Id, cancellationToken))!);
        }, cancellationToken);
    }
}

// ---- Delete -------------------------------------------------------------------------------------------------------

/// <summary>Soft-deletes an activity: a member only what they did themselves (403 <c>not_yours</c>). Activities are append-only: there is no edit; a mistake is deleted and logged again.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record DeleteActivityCommand(Guid Id) : IRequest<Result>, IMutatingCommand;

public sealed class DeleteActivityCommandHandler(ITenantContext tenant, IUserAccess access, IActivityRepository activities, IClock clock, IUnitOfWork uow)
    : IRequestHandler<DeleteActivityCommand, Result>
{
    public async Task<Result> Handle(DeleteActivityCommand request, CancellationToken cancellationToken)
    {
        if (await activities.GetAsync(request.Id, cancellationToken) is not { } activity)
        {
            return CrmErrors.ActivityNotFound;
        }

        if ((activity.ByUserId is null || activity.ByUserId != tenant.UserId) && !await access.IsManagerAsync(tenant, cancellationToken))
        {
            return CrmErrors.NotYours;
        }

        activity.MarkDeleted(clock.UtcNow);
        await uow.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

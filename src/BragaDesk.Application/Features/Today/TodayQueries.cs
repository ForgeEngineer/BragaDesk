using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Replies;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Messages;
using BragaDesk.Domain.Today;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Today;

/// <summary>
/// The Today page, all of it. <see cref="Take"/>: how many items ("Show more" asks for more).
/// <see cref="MoreNewContacts"/>: suggestions on top of the daily number ("Show 5 more").
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetTodayQuery(int Take = GetTodayQuery.DefaultTake, int MoreNewContacts = 0) : IRequest<Result<TodayDto>>
{
    public const int DefaultTake = 10;
    public const int MaxTake = 200;
    public const int MaxMoreNewContacts = 100;
}

public sealed class GetTodayQueryValidator : AbstractValidator<GetTodayQuery>
{
    public GetTodayQueryValidator()
    {
        RuleFor(q => q.Take).InclusiveBetween(1, GetTodayQuery.MaxTake);
        RuleFor(q => q.MoreNewContacts).InclusiveBetween(0, GetTodayQuery.MaxMoreNewContacts);
    }
}

public sealed class GetTodayQueryHandler(
    ITenantContext tenant,
    TodayBuilder builder,
    ITodayRepository repository,
    IIdentityService identity,
    ICompanyRepository companies,
    IPersonRepository people,
    IReplyStore replies,
    IClock clock) : IRequestHandler<GetTodayQuery, Result<TodayDto>>
{
    public async Task<Result<TodayDto>> Handle(GetTodayQuery request, CancellationToken cancellationToken)
    {
        if (tenant.UserId is not { } userId
            || await builder.BuildAsync(cancellationToken) is not { } built
            || await identity.FindByIdAsync(userId, cancellationToken) is not { } user)
        {
            return CrmErrors.NoAccount;
        }

        var items = built.Items;
        var shown = items.Take(request.Take).ToList();
        var picks = await PickAsync(built, request.MoreNewContacts, cancellationToken);

        // The records behind everything on the page, read together.
        var companyIds = shown.Where(i => i.Subject.Kind == TodaySubjectKind.Company).Select(i => i.Subject.Id);
        var companiesById = await companies.GetDtosAsync(companyIds.Concat(picks?.CompanyIds ?? []).ToList(), cancellationToken);
        var peopleById = await people.GetDtosAsync(shown.Select(PersonIdOf).OfType<Guid>().Distinct().ToList(), cancellationToken);

        var written = await replies.GetByActivityAsync(
            userId, shown.SelectMany(i => i.Reasons).Select(r => r.ActivityId).OfType<Guid>().Distinct().ToList(), cancellationToken);

        return new TodayDto(
            built.Today,
            $"{PartOfDay(built.Account.TimeZoneId)}, {MessageText.FirstName(user.Name)}",
            items.Count == 0 ? null : TodayText.Headline(items, StartWith(items[0], built.Facts)),
            items.Count,
            shown.ConvertAll(i =>
            {
                var company = companiesById.GetValueOrDefault(i.Subject.Id);
                var person = PersonIdOf(i) is { } id ? peopleById.GetValueOrDefault(id) : null;
                return new TodayItemDto(
                    i.Subject.Kind, i.Subject.Id, i.Name,
                    i.Reasons.Select(r =>
                    {
                        var reply = r.ActivityId is { } activityId ? written.GetValueOrDefault(activityId) : null;
                        return new TodayReasonDto(r.Reason, r.Text, r.DealId, r.TaskId, r.TaskDueOn, r.RepliedBy)
                        {
                            ReplyId = reply?.Id,
                            LastMessageId = r.LastMessageId,
                            Excerpt = reply is { NewText.Length: > 0 } ? ReplyViews.Excerpt(reply.NewText) : null,
                            UserId = r.UserId,
                        };
                    }).ToList(),
                    CanContact: i.Subject.Kind != TodaySubjectKind.Task && !i.DoNotContact && person?.EffectiveDoNotContact != true,
                    company, person);
            }),
            picks is null ? null : new NewContactsDto(
                built.Account.DailyNewContacts,
                picks.MadeToday,
                picks.MadeToday >= built.Account.DailyNewContacts,
                picks.CompanyIds.Select(id => companiesById.GetValueOrDefault(id)).OfType<Companies.CompanyDto>().ToList(),
                picks.Remaining,
                built.Account.FocusTags),
            TodayEngine.Week(built.Today, built.Settings, built.Facts).Text)
        {
            ShowsEverybody = built.Facts.Team?.ShowsEverybody == true,
        };
    }

    private async Task<Picks?> PickAsync(BuiltToday built, int more, CancellationToken ct)
    {
        if (built.Account.DailyNewContacts == 0)
        {
            return null;
        }

        var made = TodayEngine.FirstContactsOn(built.Today, built.Settings, built.Facts);
        var take = Math.Max(0, built.Account.DailyNewContacts + more - made);
        var candidates = TodayEngine.NewContacts(built.Today, built.Settings, built.Facts, built.Items);
        var nearestFirst = built.Account.NewContactsNearestFirst;
        var picks = await repository.PickNewContactsAsync(
            candidates, built.Account.FocusTags, nearestFirst && take > 0 ? candidates.Count : take, ct);
        var ids = nearestFirst ? TodayEngine.NearestFirst(picks.CompanyIds, built.Facts).Take(take).ToList() : picks.CompanyIds;
        return new Picks(made, ids, picks.Remaining);
    }

    private static Guid? PersonIdOf(TodayItem item) =>
        item.Subject.Kind == TodaySubjectKind.Person ? item.Subject.Id : item.Top.PersonId;

    // "Start with Mike": the person it is about, else the company.
    private static string StartWith(TodayItem item, TodayFacts facts) =>
        PersonIdOf(item) is { } id && MessageText.FirstName(facts.People.FirstOrDefault(p => p.Id == id)?.Name) is { } first ? first : item.Name;

    private string PartOfDay(string timeZoneId) =>
        TimeZoneInfo.ConvertTimeFromUtc(clock.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(timeZoneId)).Hour switch
        {
            < 12 => "Good morning",
            < 17 => "Good afternoon",
            _ => "Good evening",
        };

    private sealed record Picks(int MadeToday, IReadOnlyList<Guid> CompanyIds, int Remaining);
}

/// <summary>"Mine" or "Everybody" on Today, for this user only and until they change it.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record ChooseTodayViewCommand(bool Everybody) : IRequest<Result>, IMutatingCommand;

public sealed class ChooseTodayViewCommandHandler(ITeamStore team) : IRequestHandler<ChooseTodayViewCommand, Result>
{
    public async Task<Result> Handle(ChooseTodayViewCommand request, CancellationToken cancellationToken) =>
        await team.ShowEverybodyAsync(request.Everybody, cancellationToken) ? Result.Success() : CrmErrors.NoAccount;
}

/// <summary>How many items Today has: the number in the menu.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetTodayCountQuery : IRequest<Result<TodayCountDto>>;

public sealed class GetTodayCountQueryHandler(TodayBuilder builder) : IRequestHandler<GetTodayCountQuery, Result<TodayCountDto>>
{
    public async Task<Result<TodayCountDto>> Handle(GetTodayCountQuery request, CancellationToken cancellationToken) =>
        await builder.BuildAsync(cancellationToken) is { } built ? new TodayCountDto(built.Items.Count) : CrmErrors.NoAccount;
}

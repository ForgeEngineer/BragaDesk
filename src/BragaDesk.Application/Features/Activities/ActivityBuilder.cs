using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Time;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Messages;
using FluentValidation;

namespace BragaDesk.Application.Features.Activities;

/// <summary>What is logged, shared by "log" and "log with a follow-up".</summary>
public interface IActivityFields
{
    ActivityType Type { get; }
    ActivityDirection Direction { get; }
    string? Summary { get; }
    DateTime? OccurredUtc { get; }
    Guid? CompanyId { get; }
    Guid? PersonId { get; }
    Guid? DealId { get; }

    /// <summary>The observation that was in the message being logged (copied, or sent from the user's own mail app); null when none was.</summary>
    string? UsedObservation => null;
}

internal static class ActivityValidation
{
    public static void AddFieldRules<T>(AbstractValidator<T> v)
        where T : IActivityFields
    {
        v.RuleFor(a => a.Type).IsInEnum();
        v.RuleFor(a => a.Direction).IsInEnum();
        v.RuleFor(a => a.Direction)
            .Must((a, direction) => (a.Type == ActivityType.Note) == (direction == ActivityDirection.Internal))
            .When(a => Enum.IsDefined(a.Type) && Enum.IsDefined(a.Direction))
            .WithMessage(a => a.Type == ActivityType.Note
                ? "A note is always Internal."
                : $"A {a.Type} is Inbound or Outbound, not Internal.");
        v.RuleFor(a => a.Summary).RequiredText(Activity.SummaryMaxLength);
        v.RuleFor(a => a.CompanyId).OptionalId();
        v.RuleFor(a => a.PersonId).OptionalId();
        v.RuleFor(a => a.DealId).OptionalId();
        v.RuleFor(a => a.CompanyId)
            .Must((a, companyId) => companyId is not null || a.PersonId is not null || a.DealId is not null)
            .WithMessage("An activity needs a company, a person or a deal.");
        v.RuleFor(a => a.UsedObservation).OptionalText(ObservationRules.MaxLength);
    }
}

/// <summary>The records an activity is linked to, loaded from the caller's account.</summary>
public sealed record ActivityLinks(Company? Company, Person? Person, Deal? Deal);

public sealed record BuiltActivity(Activity Activity, ActivityLinks Links);

/// <summary>Checks every id and the Do Not Contact rule, then builds the activity. Adds and saves nothing.</summary>
public sealed class ActivityBuilder(
    ITenantContext tenant,
    ICompanyRepository companies,
    IPersonRepository people,
    IDealRepository deals,
    IClock clock)
{
    public async Task<Result<BuiltActivity>> BuildAsync(IActivityFields fields, CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId)
        {
            return CrmErrors.NoAccount;
        }

        // Every id is checked before anything is decided or saved.
        Company? company = null;
        if (fields.CompanyId is { } companyId && (company = await companies.GetAsync(companyId, cancellationToken)) is null)
        {
            return CrmErrors.CompanyNotFound;
        }

        Person? person = null;
        if (fields.PersonId is { } personId && (person = await people.GetAsync(personId, cancellationToken)) is null)
        {
            return CrmErrors.PersonNotFound;
        }

        Deal? deal = null;
        if (fields.DealId is { } dealId && (deal = await deals.GetAsync(dealId, cancellationToken)) is null)
        {
            return CrmErrors.DealNotFound;
        }

        var links = new ActivityLinks(company, person, deal);
        if (fields.Direction == ActivityDirection.Outbound && await ReachesDoNotContactAsync(links, cancellationToken))
        {
            return Error.Conflict(
                ErrorCodes.DoNotContact,
                "This contact is marked Do Not Contact, so outbound contact can't be logged.");
        }

        var activity = Activity.Create(
            accountId,
            fields.Type,
            fields.Direction,
            UtcInstant.From(fields.OccurredUtc) ?? clock.UtcNow,
            fields.Summary!,
            fields.CompanyId,
            fields.PersonId,
            fields.DealId,
            tenant.UserId);

        return new BuiltActivity(activity, links);
    }

    /// <summary>
    /// A logged message that had the observation in it uses it up, to be saved with the activity. Only the same text: one written
    /// since then is new.
    /// </summary>
    public async Task MarkObservationAsync(IActivityFields fields, BuiltActivity built, CancellationToken ct)
    {
        if (fields.UsedObservation is null || fields.Direction != ActivityDirection.Outbound)
        {
            return;
        }

        var (company, person, _) = built.Links;
        company ??= person?.CompanyId is { } id ? await companies.GetAsync(id, ct) : null;
        ObservedEntity? about = company is not null ? company : person;
        if (about?.Observation is { } text && text == ObservationRules.Normalize(fields.UsedObservation))
        {
            about.UseObservation(built.Activity.OccurredUtc, MessageText.FirstName(person?.Name));
        }
    }

    /// <summary>True when the company, the person (or their company), or the deal's company or person is Do Not Contact.</summary>
    public async Task<bool> ReachesDoNotContactAsync(ActivityLinks links, CancellationToken ct)
    {
        if (links.Company?.DoNotContact == true || await IsDoNotContactAsync(links.Person, ct))
        {
            return true;
        }

        if (links.Deal is not { } deal)
        {
            return false;
        }

        if (deal.CompanyId is { } dealCompanyId
            && (await companies.GetAsync(dealCompanyId, ct))?.DoNotContact == true)
        {
            return true;
        }

        return deal.PersonId is { } dealPersonId && await IsDoNotContactAsync(await people.GetAsync(dealPersonId, ct), ct);
    }

    private async Task<bool> IsDoNotContactAsync(Person? person, CancellationToken ct)
    {
        if (person is null)
        {
            return false;
        }

        var own = person.CompanyId is { } id ? await companies.GetAsync(id, ct) : null;
        return person.CompanyId is not null && own is null
            ? person.DoNotContact // linked company unreadable (data damage): the person's own flag still counts
            : person.IsEffectivelyDoNotContact(own);
    }
}

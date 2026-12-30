using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Features.Companies.Commands.CreateCompany;
using BragaDesk.Application.Features.Companies.Commands.UpdateCompany;
using BragaDesk.Application.Features.Deals.Commands;
using BragaDesk.Application.Features.People.Commands;
using BragaDesk.Application.Features.Tasks;
using BragaDesk.Application.Features.Team;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Capture;

/// <summary>
/// Saves what the user approved, in ONE transaction: everything or nothing. Each part goes through its own normal command, so
/// the same rules, checks and errors apply. Nothing here comes from the AI: only what the user sent back.
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record ConfirmCaptureCommand(
    CaptureWho? Contact,
    CaptureActivity? Activity = null,
    IReadOnlyList<CaptureTask>? Tasks = null,
    CaptureDeal? Deal = null,
    string? Phone = null,
    string? Email = null,
    CaptureOptOut? OptOut = null,
    CaptureInCharge? InCharge = null) : IRequest<Result<CaptureSavedDto>>, IMutatingCommand;

/// <summary>An existing person or company, or a new person and/or a new company (a new person may join an existing company).</summary>
public sealed record CaptureWho(Guid? PersonId = null, Guid? CompanyId = null, string? NewPersonName = null, string? NewCompanyName = null);

/// <param name="Summary">The user's own words.</param>
/// <param name="OccurredOn">A day of the account's calendar; null = just now.</param>
public sealed record CaptureActivity(ActivityType Type, ActivityDirection Direction, string? Summary, DateOnly? OccurredOn = null);

/// <param name="AssignedToUserId">Only when the user chose somebody; null: their own.</param>
public sealed record CaptureTask(string? Title, DateOnly? DueOn = null, Guid? AssignedToUserId = null);

/// <summary>The user chose who is in charge of them from now on; <see cref="UserId"/> null: nobody.</summary>
public sealed record CaptureInCharge(Guid? UserId);

/// <param name="Id">The deal to change; null = a new one, which needs a title.</param>
/// <param name="Value">With an <paramref name="Id"/>, null leaves the deal's own value; the same for the other fields.</param>
/// <param name="ChangeValue">The user approved replacing the value the deal has now. Without it another value is refused.</param>
public sealed record CaptureDeal(
    Guid? Id = null, string? Title = null, decimal? Value = null, DealStage? Stage = null, DateOnly? ExpiresOn = null, bool ChangeValue = false);

/// <param name="WholeCompany">Also the person's company and everyone in it.</param>
public sealed record CaptureOptOut(bool WholeCompany = false);

public sealed record CaptureSavedDto(Guid? CompanyId, Guid? PersonId, Guid? DealId, Guid? ActivityId, IReadOnlyList<Guid> TaskIds);

public sealed class ConfirmCaptureCommandValidator : AbstractValidator<ConfirmCaptureCommand>
{
    public ConfirmCaptureCommandValidator()
    {
        RuleFor(c => c.Contact).Cascade(CascadeMode.Stop)
            .Must(w => w is not null && (w.PersonId ?? w.CompanyId) is not null != (w.NewPersonName is not null || w.NewCompanyName is not null)
                || w is { PersonId: null, CompanyId: not null, NewPersonName: not null, NewCompanyName: null })
            .WithMessage("Choose who this is about.");
        RuleFor(c => c.Contact!.PersonId).OptionalId().OverridePropertyName("contact.personId").When(c => c.Contact is not null);
        RuleFor(c => c.Contact!.CompanyId).OptionalId().OverridePropertyName("contact.companyId").When(c => c.Contact is not null);
        RuleFor(c => c.Tasks).Must(t => t is null || (t.Count <= CapturePrompt.MaxTasks && t.All(x => x is not null)))
            .WithMessage($"At most {CapturePrompt.MaxTasks} tasks at a time.");
        RuleFor(c => c.Deal!.Stage).Must(s => s is null || Enum.IsDefined(s.Value)).OverridePropertyName("deal.stage")
            .WithMessage("The stage is not known.").When(c => c.Deal is not null);
        RuleFor(c => c)
            .Must(c => c.Activity is not null || c.Tasks is { Count: > 0 } || c.Deal is not null || c.OptOut is not null
                || !string.IsNullOrWhiteSpace(c.Phone) || !string.IsNullOrWhiteSpace(c.Email)
                || c.Contact?.NewPersonName is not null || c.Contact?.NewCompanyName is not null)
            .OverridePropertyName("items")
            .WithMessage("There is nothing to save.");
    }
}

public sealed class ConfirmCaptureCommandHandler(
    IMediator mediator,
    ITenantContext tenant,
    IAccountRepository accounts,
    IPersonRepository people,
    ICompanyRepository companies,
    IDealRepository deals,
    ContactOptOut optOut,
    IClock clock,
    IUnitOfWork uow) : IRequestHandler<ConfirmCaptureCommand, Result<CaptureSavedDto>>
{
    public async Task<Result<CaptureSavedDto>> Handle(ConfirmCaptureCommand request, CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId || await accounts.GetTimeZoneIdAsync(accountId, cancellationToken) is not { } zone)
        {
            return CrmErrors.NoAccount;
        }

        return await uow.InTransactionAsync(() => SaveAsync(request, zone, cancellationToken), cancellationToken);
    }

    // Any failure returns at once, and the transaction undoes what was saved before it.
    private async Task<Result<CaptureSavedDto>> SaveAsync(ConfirmCaptureCommand request, string zone, CancellationToken ct)
    {
        var who = await ContactAsync(request, ct);
        if (who.IsFailure)
        {
            return who.Error!;
        }

        var (companyId, personId) = who.Value;
        var deal = request.Deal is { } wanted ? await DealAsync(wanted, companyId, personId, ct) : Result<Guid?>.Success(null);
        if (deal.IsFailure)
        {
            return In("deal", deal.Error!);
        }

        // Before Do Not Contact is set: what is logged here is the contact in which they asked.
        Guid? activityId = null;
        if (request.Activity is { } activity)
        {
            if (activity.OccurredOn > AccountCalendar.Today(clock.UtcNow, zone))
            {
                return Error.Validation(new Dictionary<string, string[]> { ["activity.occurredOn"] = ["Choose today or an earlier day."] });
            }

            var occurredUtc = activity.OccurredOn is { } day ? AccountCalendar.Moment(day, clock.UtcNow, zone) : clock.UtcNow;
            var logged = await mediator.Send(
                new LogActivityCommand(activity.Type, activity.Direction, activity.Summary, occurredUtc, companyId, personId, deal.Value), ct);
            if (logged.IsFailure)
            {
                return In("activity", logged.Error!);
            }

            activityId = logged.Value.Id;
        }

        var taskIds = new List<Guid>();
        foreach (var (task, index) in (request.Tasks ?? []).Select((task, index) => (task, index)))
        {
            var created = await mediator.Send(new CreateTaskCommand(task.Title, task.DueOn, companyId, personId, deal.Value, task.AssignedToUserId), ct);
            if (created.IsFailure)
            {
                return In($"tasks[{index}]", created.Error!);
            }

            taskIds.Add(created.Value.Id);
        }

        // After the activity, which may have put this user in charge.
        if (request.InCharge is { } chosen)
        {
            var failed = companyId is { } theirs
                ? (await mediator.Send(new PutInChargeOfCompanyCommand(theirs, chosen.UserId), ct)).Error
                : (await mediator.Send(new PutInChargeOfPersonCommand(personId!.Value, chosen.UserId), ct)).Error;
            if (failed is not null)
            {
                return In("inCharge", failed);
            }
        }

        if (request.OptOut is { } asked)
        {
            var person = personId is { } p ? await people.GetAsync(p, ct) : null;
            var company = companyId is { } c && (person is null || asked.WholeCompany) ? await companies.GetAsync(c, ct) : null;
            await optOut.ApplyAsync(person, company, ct);
            await uow.SaveChangesAsync(ct);
        }

        return new CaptureSavedDto(companyId, personId, deal.Value, activityId, taskIds);
    }

    // Creates the new ones, and puts the phone and email on the person, or on the company when there is no person.
    private async Task<Result<(Guid? CompanyId, Guid? PersonId)>> ContactAsync(ConfirmCaptureCommand request, CancellationToken ct)
    {
        var who = request.Contact!;
        var (phone, email) = (Blank(request.Phone), Blank(request.Email));
        var companyId = who.CompanyId;

        if (who.PersonId is { } personId)
        {
            if (await people.GetAsync(personId, ct) is not { } person)
            {
                return CrmErrors.PersonNotFound;
            }

            if (companyId is not null && companyId != person.CompanyId)
            {
                return await companies.ExistsAsync(companyId.Value, ct)
                    ? Error.Rule(ErrorCodes.PersonNotInCompany, "This person is not at that company.")
                    : CrmErrors.CompanyNotFound;
            }

            if (phone is not null || email is not null)
            {
                var updated = await mediator.Send(
                    new UpdatePersonCommand(person.Id, person.Name, person.Title, email ?? person.Email, phone ?? person.Phone, person.LinkedInUrl, person.Source), ct);
                if (updated.IsFailure)
                {
                    return updated.Error!;
                }
            }

            return (person.CompanyId, person.Id);
        }

        var isForPerson = who.NewPersonName is not null;
        if (who.NewCompanyName is not null)
        {
            var created = await mediator.Send(
                new CreateCompanyCommand(who.NewCompanyName, null, isForPerson ? null : phone, isForPerson ? null : email, null, null, null), ct);
            if (created.IsFailure)
            {
                return In("contact", created.Error!, "newCompanyName");
            }

            companyId = created.Value.Id;
        }
        else if (companyId is { } existing)
        {
            if (await companies.GetAsync(existing, ct) is not { } company)
            {
                return CrmErrors.CompanyNotFound;
            }

            if (!isForPerson && (phone is not null || email is not null))
            {
                var updated = await mediator.Send(
                    new UpdateCompanyCommand(
                        company.Id, company.Name, company.Website, phone ?? company.Phone, email ?? company.Email, company.Industry, company.City, company.State, company.Source,
                        company.ZipCode), ct);
                if (updated.IsFailure)
                {
                    return updated.Error!;
                }
            }
        }

        if (!isForPerson)
        {
            return (companyId, null);
        }

        var added = await mediator.Send(new CreatePersonCommand(who.NewPersonName, null, email, phone, null, companyId), ct);
        return added.IsFailure ? In("contact", added.Error!, "newPersonName") : (companyId, added.Value.Id);
    }

    private async Task<Result<Guid?>> DealAsync(CaptureDeal wanted, Guid? companyId, Guid? personId, CancellationToken ct)
    {
        Guid id;
        var isNew = wanted.Id is null;
        var isClosing = wanted.Stage is DealStage.Won or DealStage.Lost;
        if (wanted.Id is { } existing)
        {
            if (await deals.GetAsync(existing, ct) is not { } deal)
            {
                return CrmErrors.DealNotFound;
            }

            id = deal.Id;
            var isTheirs = (deal.CompanyId is not null && deal.CompanyId == companyId) || (deal.PersonId is not null && deal.PersonId == personId);
            if (!isTheirs)
            {
                return Error.Validation(new Dictionary<string, string[]> { ["id"] = ["This deal is with somebody else."] });
            }

            if (wanted.Value is { } value && deal.Value is { } now && value != now && !wanted.ChangeValue)
            {
                return Error.Validation(new Dictionary<string, string[]> { ["value"] = ["This deal has another value now. Tick the change to replace it."] });
            }

            var changed = await mediator.Send(
                new UpdateDealCommand(
                    id, Blank(wanted.Title) ?? deal.Title, wanted.Value ?? deal.Value, wanted.ExpiresOn ?? deal.ExpiresOn, deal.ExpectedCloseOn, deal.ProposalUrl), ct);
            if (changed.IsFailure)
            {
                return changed.Error!;
            }
        }
        else
        {
            var created = await mediator.Send(
                new CreateDealCommand(wanted.Title, companyId, personId, isClosing ? DealStage.New : wanted.Stage ?? DealStage.New, wanted.Value, wanted.ExpiresOn), ct);
            if (created.IsFailure)
            {
                return created.Error!;
            }

            id = created.Value.Id;
        }

        var moved = wanted.Stage switch
        {
            DealStage.Won => await mediator.Send(new MarkDealWonCommand(id), ct),
            DealStage.Lost => await mediator.Send(new MarkDealLostCommand(id, null), ct),
            { } open when !isNew => await mediator.Send(new MoveDealStageCommand(id, open), ct),
            _ => null,
        };
        return moved is { IsFailure: true } ? moved.Error! : id;
    }

    private static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    // The normal command's field names ("title") become this request's ("tasks[0].title").
    private static Error In(string part, Error error, string? nameField = null) =>
        error.FieldErrors is not { } fields ? error : error with
        {
            FieldErrors = fields.ToDictionary(f => f.Key switch
            {
                "name" when nameField is not null => $"{part}.{nameField}",
                "phone" or "email" when nameField is not null => f.Key,
                "dealId" or "companyId" or "personId" => f.Key,
                _ => $"{part}.{f.Key}",
            }, f => f.Value),
        };
}

// ---- The contact's open deals ------------------------------------------------------------------------------------

/// <summary>The open deals a capture may change: the person's and their company's.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetCaptureDealsQuery(Guid? CompanyId, Guid? PersonId) : IRequest<Result<IReadOnlyList<CaptureOpenDeal>>>;

public sealed record CaptureOpenDeal(Guid Id, string Title, DealStage Stage, decimal? Value, DateOnly? ExpiresOn);

public sealed class GetCaptureDealsQueryHandler(IDealRepository deals) : IRequestHandler<GetCaptureDealsQuery, Result<IReadOnlyList<CaptureOpenDeal>>>
{
    public async Task<Result<IReadOnlyList<CaptureOpenDeal>>> Handle(GetCaptureDealsQuery request, CancellationToken cancellationToken) =>
        Result<IReadOnlyList<CaptureOpenDeal>>.Success(await deals.GetOpenOfAsync(request.CompanyId, request.PersonId, cancellationToken));
}

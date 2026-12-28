using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Time;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Features.Demo;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Capture;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Capture;

/// <summary>
/// "What happened?": reads a text and proposes what to save. Saves NOTHING but the AI's cost; <see cref="ConfirmCaptureCommand"/>
/// saves what the user approved.
/// </summary>
/// <param name="CompanyId">The contact already chosen (on their page), or null.</param>
/// <param name="PersonId">As <paramref name="CompanyId"/>.</param>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record ProposeCaptureCommand(string? Text, Guid? CompanyId = null, Guid? PersonId = null)
    : IRequest<Result<CaptureProposalDto>>, IMutatingCommand;

/// <param name="OtherCustomers">Not empty: the text is about more than one customer, so nothing is proposed. Log one at a time.</param>
public sealed record CaptureProposalDto(IReadOnlyList<string> OtherCustomers, CaptureContactDto? Contact, CaptureReading? Reading)
{
    /// <summary>
    /// Teammates the text names. Not empty: whose task it is, and who is in charge, is asked, and never taken from the text.
    /// </summary>
    public IReadOnlyList<Guid> Teammates { get; init; } = [];
}

/// <param name="Mentions">The text names a company that is not the one already chosen.</param>
public sealed record CaptureContactDto(
    ContactState State,
    IReadOnlyList<ContactOption> Options,
    string? NewPersonName,
    string? NewCompanyName,
    ContactOption? NewInCompany,
    string? Mentions);

public sealed class ProposeCaptureCommandValidator : AbstractValidator<ProposeCaptureCommand>
{
    public ProposeCaptureCommandValidator()
    {
        RuleFor(c => c.Text).RequiredText(Activity.SummaryMaxLength);
        RuleFor(c => c.CompanyId).OptionalId();
        RuleFor(c => c.PersonId).OptionalId();
    }
}

public sealed class ProposeCaptureCommandHandler(
    ITenantContext tenant, IAccountRepository accounts, IContactNames contacts, ITeamStore team, IClock clock, CaptureReader reader, IAiSetup ai)
    : IRequestHandler<ProposeCaptureCommand, Result<CaptureProposalDto>>
{
    public async Task<Result<CaptureProposalDto>> Handle(ProposeCaptureCommand request, CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId || await accounts.GetTimeZoneIdAsync(accountId, cancellationToken) is not { } zone)
        {
            return CrmErrors.NoAccount;
        }

        // The chosen contact is checked before anything is paid for.
        var people = await contacts.PeopleAsync(cancellationToken);
        var companies = await contacts.CompaniesAsync(cancellationToken);
        var person = people.FirstOrDefault(p => p.PersonId == request.PersonId && request.PersonId is not null);
        var company = companies.FirstOrDefault(c => c.CompanyId == (person?.CompanyId ?? request.CompanyId));
        if (request.PersonId is not null && person is null)
        {
            return CrmErrors.PersonNotFound;
        }

        if (request.CompanyId is not null && company is null)
        {
            return CrmErrors.CompanyNotFound;
        }

        var text = request.Text!.Trim();
        if (ai.Examples.Count > 0 && !ai.Examples.Contains(text))
        {
            return DemoErrors.OnlyExamples;
        }

        // Teammates' names stay here, also of those who left: the AI reads "a colleague", unless a customer has the same name.
        var others = (await team.GetMembersAsync(cancellationToken)).Where(m => m.Id != tenant.UserId).ToList();
        var teammates = others.Select(m => new Teammate(m.Id, m.Name)).ToList();
        var named = TeammateNames.In(text, teammates);
        var forAi = TeammateNames.Hide(text, teammates, name => ContactMatcher.Find(name, null, people, companies).Options.Count > 0);
        var read = await reader.ReadAsync(forAi, clock.TodayIn(zone), cancellationToken);
        if (read.IsFailure)
        {
            return read.Error!;
        }

        var reading = named.Count == 1 ? WithName(read.Value, teammates.First(t => t.Id == named[0]).Name) : read.Value;
        return reading.OtherCustomers.Count > 0
            ? new CaptureProposalDto(Everyone(reading), null, null)
            : new CaptureProposalDto([], Contact(reading, person, company, people, companies), reading) { Teammates = named.Where(id => others.Any(m => m.Id == id && m.IsActive)).ToList() };
    }

    private static CaptureReading WithName(CaptureReading reading, string name)
    {
        string Show(string title) => TeammateNames.Show(title, name) is { Length: <= TaskItem.TitleMaxLength } shown ? shown : title;
        return reading with
        {
            Tasks = reading.Tasks.Select(t => t with { Title = Show(t.Title) }).ToList(),
            Deal = reading.Deal is { } deal ? deal with { Title = Show(deal.Title) } : null,
        };
    }

    private static IReadOnlyList<string> Everyone(CaptureReading reading) =>
        ((reading.CompanyName ?? reading.PersonName) is { } main ? reading.OtherCustomers.Prepend(main) : reading.OtherCustomers).ToList();

    private static CaptureContactDto Contact(
        CaptureReading reading, ContactOption? person, ContactOption? company, IReadOnlyList<ContactOption> people, IReadOnlyList<ContactOption> companies)
    {
        var mentions = company is not null && reading.CompanyName is { } named && !ContactMatcher.IsCompany(named, company.CompanyName!) ? named : null;
        if (person is not null)
        {
            return new CaptureContactDto(ContactState.Found, [person], null, null, null, mentions);
        }

        if (company is not null)
        {
            // On a company's page only its own people are meant.
            var there = reading.PersonName is { } name && !ContactMatcher.IsCompany(name, company.CompanyName!)
                ? ContactMatcher.Find(name, null, people.Where(p => p.CompanyId == company.CompanyId).ToList(), [])
                : null;
            return there is null
                ? new CaptureContactDto(ContactState.Found, [company], null, null, null, mentions)
                : new CaptureContactDto(there.State, there.Options, there.NewPersonName, null, there.State == ContactState.Found ? null : company, mentions);
        }

        var match = ContactMatcher.Find(reading.PersonName, reading.CompanyName, people, companies);
        return new CaptureContactDto(match.State, match.Options, match.NewPersonName, match.NewCompanyName, match.NewInCompany, null);
    }
}

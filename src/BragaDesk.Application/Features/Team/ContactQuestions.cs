using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Email;
using BragaDesk.Application.Features.Messages;
using BragaDesk.Application.Features.Replies;
using BragaDesk.Application.Features.Templates;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Contacts;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Team;

/// <param name="Seen">What the user already said yes to (<see cref="AskedContact.Seen"/>).</param>
/// <param name="OwnIsFine">Their own email of the last days is no question here.</param>
/// <param name="SettledUntilUtc">Only what teammates did after this is new: the moment of the message being answered, or sent again.</param>
public sealed record ContactAnswer(string? Seen = null, bool OwnIsFine = false, DateTime? SettledUntilUtc = null);

/// <summary>
/// The one question before contacting someone, the same for Write message, Send, copy, the user's own mail app and a call. The
/// rules are <see cref="ContactQuestion"/>.
/// </summary>
public sealed class ContactQuestions(ITeamStore team, IClock clock)
{
    /// <param name="to">Already checked: Do Not Contact is stronger, and comes first.</param>
    /// <returns>Null when there is nothing (left) to ask.</returns>
    public async Task<AskedContact?> AskAsync(
        MessageContact to, EmailRecipient? recipient, DateTime? lastEmailedUtc, ContactAnswer answer, CancellationToken ct)
    {
        var (now, zone) = (clock.UtcNow, to.Account.TimeZoneId);
        var teammates = await team.GetTeammateFactsAsync(
            to.Company?.Id, to.Person?.Id, recipient?.Address, ContactQuestion.CountsFrom(now, zone), ct);
        var account = to.Company?.Name ?? to.Person!.Name;
        return ContactQuestion.Ask(
            new ContactFacts(recipient?.ShortName ?? account, account, teammates.InCharge, teammates.Contacts, lastEmailedUtc),
            now, zone, answer.Seen, answer.OwnIsFine, answer.SettledUntilUtc);
    }
}

/// <param name="Text">"Ana called them yesterday."; null: go ahead.</param>
/// <param name="Seen">Goes along with the message, so the same is not asked again.</param>
public sealed record ContactCheckDto(string? Text, string? Seen);

/// <summary>
/// Before "Write message" opens, or a call: did a teammate just contact them, or is one in charge? With one user there is never a
/// question. 409 <c>do_not_contact</c>, as for every message. Changes nothing.
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record CheckContactQuery(Guid? CompanyId, Guid? PersonId, Guid? AnswersId = null) : IRequest<Result<ContactCheckDto>>;

public sealed class CheckContactQueryValidator : AbstractValidator<CheckContactQuery>
{
    public CheckContactQueryValidator() => this.ContactRules(q => q.CompanyId, q => q.PersonId);
}

public sealed class CheckContactQueryHandler(
    MessageRecipients recipients, AnsweredMessages answeredMessages, IEmailStore emails, ContactQuestions questions)
    : IRequestHandler<CheckContactQuery, Result<ContactCheckDto>>
{
    public async Task<Result<ContactCheckDto>> Handle(CheckContactQuery request, CancellationToken cancellationToken)
    {
        var found = await recipients.FindContactAsync(request.CompanyId, request.PersonId, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error!;
        }

        var to = found.Value;
        var answering = await answeredMessages.FindAsync(request.AnswersId, to, cancellationToken);
        if (answering.IsFailure)
        {
            return answering.Error!;
        }

        var theirs = answering.Value.Theirs;
        var recipient = AnsweredMessages.Address(theirs, to);
        var last = (await emails.GetHistoryAsync(request.CompanyId, request.PersonId, recipient?.Address, cancellationToken)).LastEmailedUtc;
        var asked = await questions.AskAsync(to, recipient, last, new ContactAnswer(null, theirs is not null, theirs?.OccurredUtc), cancellationToken);

        // Only the user's own email: that is asked at Send, as with one user.
        return asked is { IsAboutTeam: true } ? new ContactCheckDto(asked.Text, asked.Seen) : new ContactCheckDto(null, null);
    }
}

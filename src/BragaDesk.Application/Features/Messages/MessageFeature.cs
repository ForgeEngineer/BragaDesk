using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Features.Email;
using BragaDesk.Application.Features.Replies;
using BragaDesk.Application.Features.Team;
using BragaDesk.Application.Features.Templates;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Contacts;
using BragaDesk.Domain.Email;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Messages;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Messages;

// ---- What "Write message" starts with ------------------------------------------------------------------------------

/// <summary>All that "Write message" needs to know about a contact, with or without a mailbox.</summary>
/// <param name="Footer">Exactly what goes under an email; null while there is no postal address.</param>
/// <param name="FooterRequired">False once they have replied: then the footer is the user's choice, and off.</param>
/// <param name="Empty">What a message could ask for and there is nothing to put there.</param>
/// <param name="CompanyId">Whose observation it is: the company's, or the person's own when they have none.</param>
public sealed record MessageContextDto(
    string? Footer, bool FooterRequired, IReadOnlyList<MessagePiece> Empty, ObservationDto Observation, Guid? CompanyId, Guid? PersonId);

[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetMessageContextQuery(Guid? CompanyId, Guid? PersonId, Guid? AnswersId = null) : IRequest<Result<MessageContextDto>>;

public sealed class GetMessageContextQueryValidator : AbstractValidator<GetMessageContextQuery>
{
    public GetMessageContextQueryValidator() => this.ContactRules(q => q.CompanyId, q => q.PersonId);
}

public sealed class GetMessageContextQueryHandler(MessageRecipients recipients, IEmailStore store, AnsweredMessages answeredMessages, IClock clock)
    : IRequestHandler<GetMessageContextQuery, Result<MessageContextDto>>
{
    public async Task<Result<MessageContextDto>> Handle(GetMessageContextQuery request, CancellationToken cancellationToken)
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

        var history = await store.GetHistoryAsync(request.CompanyId, request.PersonId, EmailSender.Address(to)?.Address, cancellationToken);
        var empty = MessageText.Empty(to.Values).ToList();
        if (to.Account.PostalAddress is null)
        {
            empty.Add(MessagePiece.PostalAddress);
        }

        return new MessageContextDto(
            to.Footer, EmailRules.IsFooterRequired(history.HasReplied || answering.Value.Theirs is not null), empty, ObservationDto.From(to.Observed, clock.UtcNow, to.Account.TimeZoneId),
            to.Company?.Id, to.Company is null ? to.Person?.Id : null);
    }
}

// ---- Copy, or "Open in my email app" -------------------------------------------------------------------------------

/// <summary>
/// The same checks as sending, for a message that leaves in another way: copied, or in the user's own mail app. The answer is the
/// complete text to use. Nothing is saved.
/// </summary>
/// <param name="SeenFooter">What the screen showed under the message ("" for nothing); null when nobody looked.</param>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record CheckMessageQuery(
    Guid? CompanyId,
    Guid? PersonId,
    MessageChannel Channel,
    string? Subject,
    string? Body,
    bool IncludeFooter = false,
    bool ObservationAgain = false,
    bool WordsAnyway = false,
    string? SeenFooter = null,
    Guid? AnswersId = null,
    string? SeenContact = null) : IRequest<Result<CheckedMessageDto>>
{
    public override string ToString() => nameof(CheckMessageQuery);
}

/// <param name="Text">With the footer, when it has one.</param>
public sealed record CheckedMessageDto(string? Subject, string Text);

public sealed class CheckMessageQueryValidator : AbstractValidator<CheckMessageQuery>
{
    public CheckMessageQueryValidator()
    {
        this.ContactRules(m => m.CompanyId, m => m.PersonId);
        RuleFor(m => m.Channel).IsInEnum();
        RuleFor(m => m.SeenContact).OptionalText(ContactQuestion.SeenMaxLength);
        RuleFor(m => m.Subject).MessageSubject().When(m => m.Channel == MessageChannel.Email);
        RuleFor(m => m.Body).MessageBody();
    }
}

public sealed class CheckMessageQueryHandler(
    MessageRecipients recipients, IEmailStore store, AnsweredMessages answeredMessages, ContactQuestions questions, IClock clock)
    : IRequestHandler<CheckMessageQuery, Result<CheckedMessageDto>>
{
    public async Task<Result<CheckedMessageDto>> Handle(CheckMessageQuery request, CancellationToken cancellationToken)
    {
        var found = await recipients.FindContactAsync(request.CompanyId, request.PersonId, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error!;
        }

        var to = found.Value;
        var isEmail = request.Channel == MessageChannel.Email;
        var answering = await answeredMessages.FindAsync(request.AnswersId, to, cancellationToken);
        if (answering.IsFailure)
        {
            return answering.Error!;
        }

        var address = AnsweredMessages.Address(answering.Value.Theirs, to)?.Address;
        if (isEmail && address is not null && await store.IsDoNotContactAsync(null, null, address, cancellationToken))
        {
            return EmailErrors.DoNotContact;
        }

        var body = request.Body!.Trim().ReplaceLineEndings("\n");
        var subject = isEmail ? request.Subject!.Trim() : null;
        if (MessageCheck.Refuse(to, isEmail, subject, body, new MessageAnswers(request.ObservationAgain, request.WordsAnyway), clock.UtcNow) is { } refusal)
        {
            return refusal;
        }

        // About teammates only: their own email of the last days is asked about at Send, never here.
        var theirs = answering.Value.Theirs;
        if (await questions.AskAsync(
            to, AnsweredMessages.Address(theirs, to), null, new ContactAnswer(request.SeenContact, OwnIsFine: true, theirs?.OccurredUtc), cancellationToken) is { } asked)
        {
            return EmailErrors.ContactedRecently(asked);
        }

        if (!isEmail)
        {
            return new CheckedMessageDto(null, body);
        }

        var history = await store.GetHistoryAsync(request.CompanyId, request.PersonId, address, cancellationToken);
        var footer = request.IncludeFooter || EmailRules.IsFooterRequired(history.HasReplied || answering.Value.Theirs is not null) ? to.Footer : null;
        return request.SeenFooter is { } seen && seen != (footer ?? string.Empty)
            ? MessageErrors.FooterChanged
            : new CheckedMessageDto(subject, EmailFooter.Append(body, footer));
    }
}

/// <summary>Rules shared by everything that carries a message.</summary>
internal static class MessageValidation
{
    public static void ContactRules<T>(
        this AbstractValidator<T> v, System.Linq.Expressions.Expression<Func<T, Guid?>> company, System.Linq.Expressions.Expression<Func<T, Guid?>> person)
    {
        var personOf = person.Compile();
        v.RuleFor(company).OptionalId();
        v.RuleFor(person).OptionalId();
        v.RuleFor(company).Must((m, companyId) => companyId is not null || personOf(m) is not null).WithMessage("A message needs a company or a person.");
    }

    public static IRuleBuilderOptions<T, string?> MessageSubject<T>(this IRuleBuilderInitial<T, string?> rule) =>
        rule.Cascade(CascadeMode.Stop)
            .Must(v => !string.IsNullOrWhiteSpace(v)).WithMessage("Write a subject.")
            .Must(v => v!.Trim().Length <= SentEmail.SubjectMaxLength).WithMessage($"At most {SentEmail.SubjectMaxLength} characters.")
            .Must(v => !HeaderText.HasBreak(v)).WithMessage("The subject has a hidden line break. Write it on one line.");

    public static IRuleBuilderOptions<T, string?> MessageBody<T>(this IRuleBuilderInitial<T, string?> rule) =>
        rule.Cascade(CascadeMode.Stop)
            .Must(v => !string.IsNullOrWhiteSpace(v)).WithMessage("Write the message first.")
            .Must(v => !v!.Contains('\0')).WithMessage("The message has a character that can't be used. Type it again.")
            .Must(v => v!.Trim().Length <= SentEmail.BodyMaxLength).WithMessage($"At most {SentEmail.BodyMaxLength} characters.");
}

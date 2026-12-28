using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Features.Messages;
using BragaDesk.Application.Features.Replies;
using BragaDesk.Application.Features.Templates;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Contacts;
using BragaDesk.Domain.Email;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Email;

// ---- Before sending -----------------------------------------------------------------------------------------------

/// <summary>What "Write message" shows before Send: who it is from and to. The footer is in <c>MessageContextDto</c>, with or without a mailbox.</summary>
/// <param name="To">Null when there is no address; <paramref name="Problem"/> says so.</param>
/// <param name="RecentlyEmailed">"yesterday", when they were emailed in the last days.</param>
/// <param name="Problem">Why nothing can be sent to them now, or null.</param>
public sealed record ComposeEmailDto(
    string FromName, string FromAddress, string? ToName, string? To, string? RecentlyEmailed, int SentToday, int DailyLimit, string? Problem);

[RequiresModule(AccountModules.CustomerManagement)]
public sealed record ComposeEmailQuery(Guid? CompanyId, Guid? PersonId, Guid? AnswersId = null) : IRequest<Result<ComposeEmailDto>>;

public sealed class ComposeEmailQueryValidator : AbstractValidator<ComposeEmailQuery>
{
    public ComposeEmailQueryValidator()
    {
        this.ContactRules(q => q.CompanyId, q => q.PersonId);
    }
}

public sealed class ComposeEmailQueryHandler(MessageRecipients recipients, UserMailbox mailboxes, IEmailStore store, AnsweredMessages answeredMessages, IClock clock)
    : IRequestHandler<ComposeEmailQuery, Result<ComposeEmailDto>>
{
    public async Task<Result<ComposeEmailDto>> Handle(ComposeEmailQuery request, CancellationToken cancellationToken)
    {
        var found = await recipients.FindContactAsync(request.CompanyId, request.PersonId, cancellationToken);
        if (found.IsFailure)
        {
            return found.Error!;
        }

        var opened = await mailboxes.OpenAsync(cancellationToken);
        if (opened.IsFailure)
        {
            return opened.Error!;
        }

        var (to, mailbox) = (found.Value, opened.Value.Mailbox);
        var answering = await answeredMessages.FindAsync(request.AnswersId, to, cancellationToken);
        if (answering.IsFailure)
        {
            return answering.Error!;
        }

        var recipient = AnsweredMessages.Address(answering.Value.Theirs, to);
        var history = await store.GetHistoryAsync(request.CompanyId, request.PersonId, recipient?.Address, cancellationToken);
        var sentToday = await store.CountSinceAsync(mailbox.UserId, EmailRules.LimitCountsFrom(clock.UtcNow, to.Account.TimeZoneId), cancellationToken);
        return new ComposeEmailDto(
            mailbox.FromName,
            mailbox.EmailAddress,
            recipient?.Name,
            recipient?.Address,
            EmailRules.RecentlyEmailed(history.LastEmailedUtc, clock.UtcNow, to.Account.TimeZoneId),
            sentToday,
            mailbox.DailyLimit,
            recipient is null ? EmailErrors.NoAddress(to.Person?.Name ?? to.Company!.Name).Message
            : sentToday >= mailbox.DailyLimit ? EmailErrors.DailyLimit(mailbox.DailyLimit).Message
            : null);
    }
}

// ---- Send ---------------------------------------------------------------------------------------------------------

/// <summary>
/// Sends ONE message to ONE person, because someone pressed Send. The answer is how it went (<see cref="EmailDto.Status"/>);
/// an error means nothing was saved or sent. The same <see cref="Key"/> always gets the same email's answer.
/// </summary>
/// <param name="To">The address on the screen.</param>
/// <param name="IncludeFooter">Only counts once they have replied; before that it is always added.</param>
/// <param name="EvenIfRecent">The user answered "Send anyway" about their own email of the last days.</param>
/// <param name="SeenContact">What they said yes to about teammates (<c>seen</c> of <c>emailed_recently</c> or of /contact-check).</param>
/// <param name="ObservationAgain">The user chose to use an observation again that already went out.</param>
/// <param name="WordsAnyway">The user saw which of their words to avoid is in it, and sends it anyway.</param>
/// <param name="AnswersId">The message of theirs that it answers.</param>
/// <param name="SeenFooter">What the screen showed under the message; when it is no longer that, nothing is sent.</param>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record SendEmailCommand(
    Guid Key,
    Guid? CompanyId,
    Guid? PersonId,
    string? To,
    string? Subject,
    string? Body,
    bool IncludeFooter = false,
    bool FollowUp = true,
    DateOnly? FollowUpOn = null,
    bool EvenIfRecent = false,
    bool ObservationAgain = false,
    bool WordsAnyway = false,
    string? SeenFooter = null,
    Guid? AnswersId = null,
    string? SeenContact = null) : IRequest<Result<EmailDto>>, IMutatingCommand
{
    public override string ToString() => nameof(SendEmailCommand);
}

public sealed class SendEmailCommandValidator : AbstractValidator<SendEmailCommand>
{
    public SendEmailCommandValidator()
    {
        RuleFor(m => m.Key).NotEmpty().WithMessage("The message has no key.");
        this.ContactRules(m => m.CompanyId, m => m.PersonId);
        RuleFor(m => m.To).Cascade(CascadeMode.Stop)
            .Must(v => !string.IsNullOrWhiteSpace(v)).WithMessage("There is nobody to send it to.")
            .Must(v => HeaderText.IsAddress(v)).WithMessage("This email address can't be used.");
        RuleFor(m => m.Subject).MessageSubject();
        RuleFor(m => m.Body).MessageBody();
        RuleFor(m => m.SeenContact).OptionalText(ContactQuestion.SeenMaxLength);
    }
}

public sealed class SendEmailCommandHandler(EmailSender sender) : IRequestHandler<SendEmailCommand, Result<EmailDto>>
{
    public Task<Result<EmailDto>> Handle(SendEmailCommand request, CancellationToken cancellationToken) =>
        sender.SendAsync(
            new EmailToSend(
                request.Key, request.CompanyId, request.PersonId, request.To!, request.Subject!, request.Body!,
                request.IncludeFooter, request.FollowUp, request.FollowUpOn, request.EvenIfRecent,
                new MessageAnswers(request.ObservationAgain, request.WordsAnyway), request.SeenFooter, AnswersId: request.AnswersId,
                SeenContact: request.SeenContact),
            cancellationToken);
}

[RequiresModule(AccountModules.CustomerManagement)]
[NotInDemo(NotInDemoAttribute.NoMailbox)]
public sealed record SendTestEmailCommand(Guid Key) : IRequest<Result<EmailDto>>, IMutatingCommand;

public sealed class SendTestEmailCommandValidator : AbstractValidator<SendTestEmailCommand>
{
    public SendTestEmailCommandValidator() => RuleFor(m => m.Key).NotEmpty().WithMessage("The message has no key.");
}

public sealed class SendTestEmailCommandHandler(EmailSender sender) : IRequestHandler<SendTestEmailCommand, Result<EmailDto>>
{
    public Task<Result<EmailDto>> Handle(SendTestEmailCommand request, CancellationToken cancellationToken) => sender.SendTestAsync(request.Key, cancellationToken);
}

// ---- How it went --------------------------------------------------------------------------------------------------

/// <summary>What became of the user's email with this key: after a reload, or when the answer never arrived. 404: it was never sent.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetEmailByKeyQuery(Guid Key) : IRequest<Result<EmailDto>>;

public sealed class GetEmailByKeyQueryHandler(UserMailbox mailboxes, ITenantContext tenant, EmailsArriving arriving) : IRequestHandler<GetEmailByKeyQuery, Result<EmailDto>>
{
    public async Task<Result<EmailDto>> Handle(GetEmailByKeyQuery request, CancellationToken cancellationToken)
    {
        await arriving.SettledAsync(tenant.UserId ?? Guid.Empty, request.Key, cancellationToken);
        return await mailboxes.FindByKeyAsync(request.Key, cancellationToken) is { } email ? EmailDto.From(email) : EmailErrors.EmailNotFound;
    }
}

/// <summary>The user's own messages nobody knows the outcome of.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetUnknownEmailsQuery : IRequest<Result<IReadOnlyList<EmailDto>>>;

public sealed class GetUnknownEmailsQueryHandler(ITenantContext tenant, IEmailStore store)
    : IRequestHandler<GetUnknownEmailsQuery, Result<IReadOnlyList<EmailDto>>>
{
    public async Task<Result<IReadOnlyList<EmailDto>>> Handle(GetUnknownEmailsQuery request, CancellationToken cancellationToken) =>
        tenant.UserId is { } userId
            ? Result<IReadOnlyList<EmailDto>>.Success((await store.GetUnknownAsync(userId, cancellationToken)).Select(EmailDto.From).ToList())
            : CrmErrors.NoAccount;
}

/// <summary>"Show message": the full text, exactly as it was sent.</summary>
/// <param name="Body">The part the user wrote, to correct and send after a failure.</param>
public sealed record EmailTextDto(Guid Id, string FromName, string FromAddress, string ToName, string ToAddress, string Subject, string Text, string Body, DateTime SentUtc);

[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetEmailTextQuery(Guid Id) : IRequest<Result<EmailTextDto>>;

public sealed class GetEmailTextQueryHandler(ITenantContext tenant, IEmailStore store) : IRequestHandler<GetEmailTextQuery, Result<EmailTextDto>>
{
    public async Task<Result<EmailTextDto>> Handle(GetEmailTextQuery request, CancellationToken cancellationToken) =>
        tenant.UserId is { } userId && await store.GetReadableAsync(userId, request.Id, cancellationToken) is { } e
            ? new EmailTextDto(e.Id, e.FromName, e.FromAddress, e.ToName, e.ToAddress, e.Subject, e.Text, e.Body, e.AcceptedUtc ?? e.StartedUtc)
            : EmailErrors.EmailNotFound;
}

/// <summary>The user looked in their Sent folder, and it is there: it is recorded like any sent email.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record ConfirmEmailSentCommand(Guid Id) : IRequest<Result<EmailDto>>, IMutatingCommand;

public sealed class ConfirmEmailSentCommandHandler(ITenantContext tenant, IEmailStore store) : IRequestHandler<ConfirmEmailSentCommand, Result<EmailDto>>
{
    public async Task<Result<EmailDto>> Handle(ConfirmEmailSentCommand request, CancellationToken cancellationToken)
    {
        if (tenant.UserId is not { } userId || await store.GetOwnAsync(userId, request.Id, cancellationToken) is not { } email)
        {
            return EmailErrors.EmailNotFound;
        }

        if (email.Status == EmailStatus.Unknown)
        {
            await store.TryRecordAsync(email.Id);
            email = (await store.GetOwnAsync(userId, request.Id, cancellationToken))!;
            if (email.Status == EmailStatus.Unknown)
            {
                throw new InvalidOperationException("The email could not be recorded."); // why is in the log; asking again is safe
            }
        }

        // Pressed twice, or in two tabs: the second one just sees that it is recorded.
        return email.Status == EmailStatus.Sent ? EmailDto.From(email) : EmailErrors.NotUnknown;
    }
}

/// <summary>
/// The user looked, and it is not there: the same message again, as a new email with its own key. Every check runs again. The
/// old one counts as not sent, and only one "send again" can ever follow from it. Nothing is asked twice; only what a teammate
/// did since the first try is new.
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record SendEmailAgainCommand(Guid Id, Guid Key, string? SeenContact = null) : IRequest<Result<EmailDto>>, IMutatingCommand;

public sealed class SendEmailAgainCommandValidator : AbstractValidator<SendEmailAgainCommand>
{
    public SendEmailAgainCommandValidator()
    {
        RuleFor(m => m.Key).NotEmpty().WithMessage("The message has no key.");
        RuleFor(m => m.SeenContact).OptionalText(ContactQuestion.SeenMaxLength);
    }
}

public sealed class SendEmailAgainCommandHandler(ITenantContext tenant, IEmailStore store, EmailSender sender)
    : IRequestHandler<SendEmailAgainCommand, Result<EmailDto>>
{
    public async Task<Result<EmailDto>> Handle(SendEmailAgainCommand request, CancellationToken cancellationToken)
    {
        if (tenant.UserId is not { } userId || await store.GetOwnAsync(userId, request.Id, cancellationToken) is not { Kind: EmailKind.Message } old)
        {
            return EmailErrors.EmailNotFound;
        }

        return await sender.SendAsync(
            new EmailToSend(
                request.Key, old.CompanyId, old.PersonId, old.ToAddress, old.Subject, old.Body, old.Footer is not null,
                old.FollowUpOn is not null, old.FollowUpOn, EvenIfRecent: true, new MessageAnswers(AskedBefore: true), Replaces: old.Id, AnswersId: old.AnswersId,
                SeenContact: request.SeenContact, SettledUntilUtc: old.StartedUtc),
            cancellationToken);
    }
}

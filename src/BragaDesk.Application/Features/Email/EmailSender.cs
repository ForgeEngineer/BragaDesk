using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Time;
using BragaDesk.Application.Features.Messages;
using BragaDesk.Application.Features.Replies;
using BragaDesk.Application.Features.Team;
using BragaDesk.Application.Features.Templates;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Email;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Messages;

namespace BragaDesk.Application.Features.Email;

/// <summary>How an email went. Not whether the request worked: a refused email is a normal answer.</summary>
/// <param name="Problem">Why it failed, in plain words.</param>
/// <param name="Notice">Something small that did not work although the email was sent.</param>
public sealed record EmailDto(
    Guid Id,
    Guid Key,
    EmailStatus Status,
    string? Problem,
    string? Notice,
    string ToName,
    string ToAddress,
    string Subject,
    Guid? CompanyId,
    Guid? PersonId,
    DateOnly? FollowUpOn,
    DateTime StartedUtc)
{
    private const string NoCopy = "It was sent, but the copy for your Sent folder could not be saved.";

    /// <summary>Taken by the server is sent, even when recording it still has to catch up.</summary>
    public static EmailDto From(SentEmail e) => new(
        e.Id, e.Key, e.AcceptedUtc is not null ? EmailStatus.Sent : e.Status,
        e.Problem is { } problem ? MailProblemWords.Of(problem, e.ReplyCode) : null,
        e.Copy == SentCopy.Failed ? NoCopy : null,
        e.ToName, e.ToAddress, e.Subject, e.CompanyId, e.PersonId, e.FollowUpOn, e.StartedUtc);
}

/// <summary>Who a message goes to, from the account's own data.</summary>
/// <param name="ShortName">"Odette", or the company.</param>
public sealed record EmailRecipient(string Name, string Address, string ShortName);

/// <summary>What one press on Send asks for.</summary>
/// <param name="To">The address the user saw. If it is no longer theirs, nothing is sent.</param>
/// <param name="SeenFooter">What the screen showed under the message ("" for nothing); null when nobody looked.</param>
/// <param name="AnswersId">The message of theirs it answers: it goes to where that came from, and stays in the conversation.</param>
/// <param name="Replaces">An email with an unknown outcome that this one is sent again for.</param>
/// <param name="SeenContact">What the user said yes to about teammates.</param>
/// <param name="SettledUntilUtc">With <paramref name="Replaces"/>: when that one was sent. Only what a teammate did later is asked about.</param>
public sealed record EmailToSend(
    Guid Key, Guid? CompanyId, Guid? PersonId, string To, string Subject, string Body, bool IncludeFooter, bool FollowUp, DateOnly? FollowUpOn,
    bool EvenIfRecent, MessageAnswers Answers, string? SeenFooter = null, Guid? Replaces = null, Guid? AnswersId = null,
    string? SeenContact = null, DateTime? SettledUntilUtc = null);

/// <summary>
/// The only way an email leaves the app, and only because a person pressed Send on that one message. In this order: every check,
/// save it (one at a time per mailbox), send it once, save how it went. It never tries again by itself.
/// </summary>
public sealed class EmailSender(
    MessageRecipients recipients,
    UserMailbox mailboxes,
    IEmailStore store,
    AnsweredMessages answeredMessages,
    IAccountRepository accounts,
    ContactQuestions questions,
    ITeamStore team,
    ITenantContext tenant,
    EmailsArriving arriving,
    IMailClient mail,
    IClock clock)
{
    /// <summary>
    /// The person's own address, else their company's. Without a person, the company's own: a colleague's personal address is
    /// never used for a message to somebody else.
    /// </summary>
    public static EmailRecipient? Address(MessageContact to)
    {
        var shortName = MessageText.FirstName(to.Person?.Name) ?? to.Company?.Name ?? string.Empty;
        return to.Person is { Email: { } own } person ? new(person.Name, own, shortName)
            : to.Company is { Email: { } theirs } company ? new(company.Name, theirs, shortName)
            : null;
    }

    public async Task<Result<EmailDto>> SendAsync(EmailToSend request, CancellationToken ct)
    {
        using var arrival = arriving.Begin(tenant.UserId ?? Guid.Empty, request.Key);

        // First of all: a key that was used before only gets its answer, whatever has changed since.
        if (await AnswerAsync(request, ct) is { } answer)
        {
            return answer;
        }

        var found = await recipients.FindContactAsync(request.CompanyId, request.PersonId, ct);
        if (found.IsFailure)
        {
            return found.Error!;
        }

        var opened = await mailboxes.OpenAsync(ct);
        if (opened.IsFailure)
        {
            return opened.Error!;
        }

        var (to, (mailbox, server)) = (found.Value, opened.Value);
        var answering = await answeredMessages.FindAsync(request.AnswersId, to, ct);
        if (answering.IsFailure)
        {
            return answering.Error!;
        }

        var theirs = answering.Value.Theirs;
        if (AnsweredMessages.Address(theirs, to) is not { } recipient)
        {
            return EmailErrors.NoAddress(to.Person?.Name ?? to.Company!.Name);
        }

        if (!string.Equals(recipient.Address, request.To.Trim(), StringComparison.OrdinalIgnoreCase))
        {
            return EmailErrors.RecipientChanged(recipient.Address);
        }

        if (await store.IsDoNotContactAsync(request.CompanyId, request.PersonId, recipient.Address, ct))
        {
            return EmailErrors.DoNotContact;
        }

        if (HeaderText.HasBreak(mailbox.FromName) || !HeaderText.IsAddress(mailbox.EmailAddress))
        {
            return EmailErrors.UnsafeAddress("Your name or email address in Settings");
        }

        if (HeaderText.HasBreak(recipient.Name) || !HeaderText.IsAddress(recipient.Address))
        {
            return EmailErrors.UnsafeAddress("Their name or email address");
        }

        if (MessageCheck.Refuse(to, isEmail: true, request.Subject, request.Body, request.Answers, clock.UtcNow) is { } notYet)
        {
            return notYet;
        }

        var history = await store.GetHistoryAsync(request.CompanyId, request.PersonId, recipient.Address, ct);
        var footer = request.IncludeFooter || EmailRules.IsFooterRequired(history.HasReplied || theirs is not null) ? to.Footer : null;
        if (request.SeenFooter is { } seen && seen != (footer ?? string.Empty))
        {
            return MessageErrors.FooterChanged;
        }

        var followUpOn = request.FollowUp
            ? request.FollowUpOn ?? clock.TodayIn(to.Account.TimeZoneId).AddDays(to.Account.FollowUpCadenceDays)
            : (DateOnly?)null;
        var email = SentEmail.Create(
            mailbox, request.Key, EmailKind.Message, recipient.Name, recipient.Address, request.Subject, request.Body,
            footer, request.CompanyId, request.PersonId, followUpOn, clock.UtcNow, theirs?.Id);

        return await DeliverAsync(email, mailbox, server, to.Account.TimeZoneId, async () =>
        {
            // Asked again while nobody else in the account can get this far: another tab, or a teammate, may just have done it.
            await team.WaitForTurnAsync(ct);
            if (await store.IsDoNotContactAsync(request.CompanyId, request.PersonId, recipient.Address, ct))
            {
                return EmailErrors.DoNotContact;
            }

            var last = (await store.GetHistoryAsync(request.CompanyId, request.PersonId, recipient.Address, ct)).LastEmailedUtc;
            var isTheirTurn = theirs is not null && (last is null || theirs.OccurredUtc >= last); // answering is not writing twice
            var answered = new ContactAnswer(request.SeenContact, request.EvenIfRecent || isTheirTurn, request.SettledUntilUtc ?? theirs?.OccurredUtc);
            if (await questions.AskAsync(to, recipient, last, answered, ct) is { } asked)
            {
                return EmailErrors.ContactedRecently(asked);
            }

            if (request.Replaces is { } old)
            {
                if (await store.LockAsync(old, ct) is not { Status: EmailStatus.Unknown, AcceptedUtc: null } unknown)
                {
                    return EmailErrors.NotUnknown;
                }

                unknown.Fail(MailProblem.UserSaidNotSent, null);
            }

            theirs?.See(clock.UtcNow);

            return null;
        }, () => AnswerAsync(request, ct), ct, theirs, arrival);
    }

    /// <summary>"Send me a test email": to the user's own address, and counted like any other.</summary>
    public async Task<Result<EmailDto>> SendTestAsync(Guid key, CancellationToken ct)
    {
        var opened = await mailboxes.OpenAsync(ct);
        if (opened.IsFailure)
        {
            return opened.Error!;
        }

        var (mailbox, server) = opened.Value;
        if (await accounts.GetTimeZoneIdAsync(mailbox.AccountId, ct) is not { } zone)
        {
            return CrmErrors.NoAccount;
        }

        var email = SentEmail.Create(
            mailbox, key, EmailKind.Test, mailbox.FromName, mailbox.EmailAddress, "Test email", TestText, null, null, null, null, clock.UtcNow);
        return await DeliverAsync(
            email, mailbox, server, zone,
            () => Task.FromResult<Error?>(null),
            async () => await store.FindByKeyAsync(mailbox.UserId, key, ct) is { } before ? Result<EmailDto>.Success(EmailDto.From(before)) : null,
            ct);
    }

    private const string TestText = "This is the test you asked for. Your mailbox is connected, and you can send emails from the app.";

    /// <param name="refuse">The last checks, made while no other email can leave this mailbox.</param>
    /// <param name="earlier">The answer when this key was used before.</param>
    private async Task<Result<EmailDto>> DeliverAsync(
        SentEmail email, Mailbox mailbox, MailServer server, string zone, Func<Task<Error?>> refuse, Func<Task<Result<EmailDto>?>> earlier, CancellationToken ct,
        ReceivedEmail? theirs = null, IDisposable? arrival = null)
    {
        Result<EmailDto>? before = null;
        var saved = await store.RunExclusiveAsync<EmailDto>(mailbox.Id, async () =>
        {
            before = await earlier();
            if (before is not null)
            {
                return before;
            }

            var since = EmailRules.LimitCountsFrom(clock.UtcNow, zone);
            if (await store.CountSinceAsync(mailbox.UserId, since, ct) >= mailbox.DailyLimit)
            {
                return EmailErrors.DailyLimit(mailbox.DailyLimit);
            }

            if (await refuse() is { } refusal)
            {
                return refusal;
            }

            store.Add(email);
            return EmailDto.From(email);
        }, ct);
        arrival?.Dispose(); // from now on the database knows
        if (saved.IsFailure || before is not null)
        {
            return saved;
        }

        // From here on nothing stops with the request: a closed tab must not leave an email nobody knows about.
        var outgoing = new OutgoingEmail(
            email.Id, email.FromName, email.FromAddress, email.ToName, email.ToAddress, email.Subject, email.Text, email.MessageId, email.StartedUtc,
            AnsweredMessages.IdOf(theirs), AnsweredMessages.ConversationOf(theirs));
        var result = await mail.SendAsync(server, outgoing);
        void Settle(SentEmail e)
        {
            switch (result.Outcome)
            {
                case MailOutcome.Accepted: e.Accept(clock.UtcNow); break;
                case MailOutcome.NotSent: e.Fail(result.Problem ?? MailProblem.ConnectionLost, result.ReplyCode); break;
                default: e.Lose(); break;
            }
        }

        // In memory too, so the answer is right even when the database is not.
        Settle(email);
        await store.TryChangeAsync(email.Id, Settle);
        if (result.Outcome == MailOutcome.Accepted)
        {
            await store.TryRecordAsync(email.Id); // when this fails, EmailRecovery does it later
            if (email.Kind == EmailKind.Message)
            {
                var copy = !mailbox.SaveCopy || server.ImapHost is null ? SentCopy.NotWanted
                    : await mail.SaveCopyAsync(server, outgoing) ? SentCopy.Saved
                    : SentCopy.Failed;
                email.SetCopy(copy);
                await store.TryChangeAsync(email.Id, e => e.SetCopy(copy));
            }
        }

        return EmailDto.From(email);
    }

    private async Task<Result<EmailDto>?> AnswerAsync(EmailToSend request, CancellationToken ct)
    {
        if (await mailboxes.FindByKeyAsync(request.Key, ct) is not { } before)
        {
            return null;
        }

        return before.IsSameMessage(request.To, request.Subject, request.Body) ? EmailDto.From(before) : EmailErrors.KeyUsed;
    }
}

/// <summary>
/// Finishes what a crash or a lost database left open. It NEVER sends: an email the server took is recorded, and one nobody is
/// waiting for any more becomes "unknown", for the user to decide.
/// </summary>
public sealed class EmailRecovery(IEmailStore store, TimeProvider time)
{
    /// <summary>Longer than sending can take, so an email that is still on its way is left alone.</summary>
    public static readonly TimeSpan AbandonedAfter = TimeSpan.FromMinutes(5);

    public async Task<int> RunAsync(CancellationToken ct)
    {
        var (unrecorded, abandoned) = await store.GetUnfinishedAsync(time.GetUtcNow().UtcDateTime - AbandonedAfter, ct);
        foreach (var id in unrecorded)
        {
            await store.TryRecordAsync(id);
        }

        foreach (var id in abandoned)
        {
            await store.TryChangeAsync(id, e => e.Lose());
        }

        return unrecorded.Count + abandoned.Count;
    }
}

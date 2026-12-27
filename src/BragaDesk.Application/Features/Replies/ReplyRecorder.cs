using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Email;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Application.Features.Replies;

/// <summary>What a message changes in the account. Changes only; the caller saves, in one transaction.</summary>
public sealed class ReplyRecorder(
    IReplyStore store, ICompanyRepository companies, IPersonRepository people, IActivityRepository activities, ContactOptOut optOut, ITeamStore team, IClock clock)
{
    // Mail servers give whole seconds, by a clock of their own; a reminder is as old as the email it was made with.
    private static readonly TimeSpan ClockMargin = TimeSpan.FromMinutes(5);

    public async Task SaveAsync(Mailbox mailbox, IReadOnlyList<SortedMail> found, CancellationToken ct)
    {
        // Asked again now that nobody else can save for this mailbox; the same message can also be there twice, in two folders.
        var keys = found.Select(m => MailboxReader.KeyOf(m.Found)).ToList();
        var known = (await store.FindReceivedAsync(mailbox.UserId, keys, ct)).Select(r => r.MessageKey).ToHashSet(StringComparer.Ordinal);
        foreach (var (mail, key) in found.Zip(keys))
        {
            if (known.Add(key))
            {
                await (mail.Kind == MailKind.Undelivered ? ReturnedAsync(mailbox, mail, key, ct) : KeepAsync(mailbox, mail, key, ct));
            }
        }
    }

    /// <summary>The contact as it is now, without what was deleted; null when nothing is left of it.</summary>
    public async Task<MailContact?> LiveContactAsync(Guid? companyId, Guid? personId, CancellationToken ct)
    {
        var person = personId is { } p ? await people.GetAsync(p, ct) : null;
        var company = (companyId ?? person?.CompanyId) is { } c ? await companies.GetAsync(c, ct) : null;
        return person is null && company is null ? null : new MailContact(company?.Id, person?.Id);
    }

    private async Task KeepAsync(Mailbox mailbox, SortedMail mail, string key, CancellationToken ct)
    {
        var (h, text) = (mail.Found.Headers, mail.Text ?? MailText.Empty);
        var elsewhere = mail.Kind == MailKind.SentElsewhere;
        var received = ReceivedEmail.Create(
            mailbox.AccountId, mailbox.UserId, key, mail.Kind, When(mail), elsewhere ? null : h.FromName, elsewhere ? mail.Address : h.FromAddress, h.Subject,
            string.Join(' ', h.References), text);
        received.Answers(mail.Sent?.Id);
        store.Add(received);
        if (mail.Kind == MailKind.Reply)
        {
            // Only what they wrote now: the quoted part has our own "no thanks" in it.
            var asked = received.NewText.Length > 0 || h.Subject.Contains(':') ? received.NewText : h.Subject;
            var person = mail.Owner.Contact?.PersonId is { } id ? await people.GetAsync(id, ct) : null;
            received.Judge(RefusalWords.Judge(asked, mail.Sent?.Text, [received.FromName, person?.Name]));
        }
        else
        {
            received.See(clock.UtcNow);
            mail.Theirs?.See(clock.UtcNow);
        }

        if (mail.Owner.Contact is { } contact)
        {
            await SettleAsync(received, contact, mail.Owner.IsStranger, ct);
        }
        else
        {
            received.Ask(MailQuestion.WhoIsIt);
        }
    }

    /// <summary>It is known whose it is: the timeline, their reminder, and what they asked for.</summary>
    public async Task SettleAsync(ReceivedEmail received, MailContact contact, bool isStranger, CancellationToken ct)
    {
        received.BelongsTo(contact.CompanyId, contact.PersonId);
        var activity = received.Log();
        activities.Add(activity);
        await team.TakeChargeAsync(activity, ct); // ours from another program is a real contact as well
        if (received.Kind != MailKind.Reply)
        {
            return;
        }

        var wroteTo = received.SentEmailId is { } sentId ? (await store.GetSentAsync(sentId, ct))?.PersonId : null;
        foreach (var reminder in await store.GetFollowUpsAsync(contact.CompanyId, [.. new[] { contact.PersonId, wroteTo }.OfType<Guid>()], received.OccurredUtc + ClockMargin, ct))
        {
            reminder.Complete(clock.UtcNow, received.UserId);
        }

        switch (received.Refusal)
        {
            case Refusal.Clear:
                await OptOutAsync(received, ct);
                break;
            case Refusal.Unclear:
                received.Ask(MailQuestion.StopWriting);
                break;
            default:
                if (isStranger)
                {
                    received.Ask(MailQuestion.AddPerson);
                }

                break;
        }
    }

    /// <summary>Do Not Contact, for the whole company as everywhere else, remembering exactly what changed.</summary>
    public async Task OptOutAsync(ReceivedEmail received, CancellationToken ct)
    {
        var person = received.PersonId is { } p ? await people.GetAsync(p, ct) : null;
        var company = (received.CompanyId ?? person?.CompanyId) is { } c ? await companies.GetAsync(c, ct) : null;
        var (personWas, companyWas) = (person?.DoNotContact, company?.DoNotContact);
        var closed = await optOut.ApplyAsync(person, company, ct);
        if (personWas == false || companyWas == false)
        {
            received.OptOut(companyWas == false ? company!.Id : null, personWas == false ? person!.Id : null, closed.Select(t => t.Id), clock.UtcNow);
        }
    }

    private async Task ReturnedAsync(Mailbox mailbox, SortedMail mail, string key, CancellationToken ct)
    {
        if (mail.Sent is not { } known || await store.GetSentAsync(known.Id, ct) is not { } sent)
        {
            return;
        }

        var wrong = mail.Report!.IsWrongAddress;
        var received = ReceivedEmail.Create(
            mailbox.AccountId, mailbox.UserId, key, MailKind.Undelivered, When(mail), sent.ToName, sent.ToAddress, string.Empty, null, MailText.Empty);
        received.Answers(sent.Id);
        received.Undelivered(wrong);
        var contact = await LiveContactAsync(sent.CompanyId, sent.PersonId, ct);
        received.BelongsTo(contact?.CompanyId, contact?.PersonId);
        if (contact is null)
        {
            received.See(clock.UtcNow); // deleted since: nobody to tell about
        }

        store.Add(received);
        sent.Bounce(clock.UtcNow);
        if (sent.ActivityId is { } activityId && await activities.GetAsync(activityId, ct) is { } activity)
        {
            activity.MarkAsNoContact();
        }

        if (wrong && contact is { } to)
        {
            var person = to.PersonId is { } p ? await people.GetAsync(p, ct) : null;
            if (person?.MarkEmailFailed(sent.ToAddress, received.OccurredUtc) != true && to.CompanyId is { } c)
            {
                (await companies.GetAsync(c, ct))?.MarkEmailFailed(sent.ToAddress, received.OccurredUtc);
            }
        }
    }

    // By the server's clock, but never from the future, and never before the message it answers, ours or theirs.
    private DateTime When(SortedMail mail)
    {
        var now = clock.UtcNow;
        var arrived = mail.Found.ArrivedUtc > now ? now : mail.Found.ArrivedUtc;
        if (mail.Kind == MailKind.SentElsewhere)
        {
            return mail.Theirs is { } theirs && arrived <= theirs.OccurredUtc ? theirs.OccurredUtc.AddMilliseconds(1) : arrived;
        }

        return mail.Sent is { } sent && arrived <= (sent.AcceptedUtc ?? sent.StartedUtc)
            ? (sent.AcceptedUtc ?? sent.StartedUtc).AddMilliseconds(1)
            : arrived;
    }
}

using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Email;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Email;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Application.Features.Replies;

/// <summary>One check at a time per mailbox in this program: a second one waits, then looks for what came in between.</summary>
public sealed class MailboxTurns
{
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _turns = new();

    public async Task<IDisposable> WaitAsync(Guid mailboxId, CancellationToken ct)
    {
        var turn = _turns.GetOrAdd(mailboxId, _ => new SemaphoreSlim(1, 1));
        await turn.WaitAsync(ct);
        return new Turn(turn);
    }

    private sealed class Turn(SemaphoreSlim turn) : IDisposable
    {
        public void Dispose() => turn.Release();
    }
}

/// <summary>
/// Looks for answers in the user's own mailbox. Reads the headers first; the text is downloaded only for a message that belongs
/// to a contact, and about any other message nothing is kept, not even in the log. The mailbox itself is never changed.
/// </summary>
public sealed class MailboxReader(
    UserMailbox mailboxes, IMailClient mail, IReplyStore store, ReplyRecorder recorder, MailboxTurns turns, IUnitOfWork uow, IClock clock)
{
    /// <summary>The most the first look goes back.</summary>
    public const int FirstLookDays = 30;

    /// <summary>How often the background check runs.</summary>
    public const int CheckEveryMinutes = 5;

    private const int BatchSize = 50;

    // The server's clock and ours are never quite the same.
    private static readonly TimeSpan ClockMargin = TimeSpan.FromMinutes(10);

    // Sent first: what the user answered from elsewhere, and the ids a server gave to our own emails, are known before the inbox is read.
    private static readonly MailFolderKind[] Folders = [MailFolderKind.Sent, MailFolderKind.Inbox, MailFolderKind.Spam];

    /// <summary>An error only when there is nothing to read. That the server did not answer is saved with the mailbox, which says so.</summary>
    public async Task<Result<MailboxDto>> CheckAsync(CancellationToken cancellationToken)
    {
        var opened = await mailboxes.OpenAsync(cancellationToken);
        if (opened.IsFailure)
        {
            return opened.Error!;
        }

        var (mailbox, server) = opened.Value;
        if (server.ImapHost is null)
        {
            return EmailErrors.NoIncoming;
        }

        using (await turns.WaitAsync(mailbox.Id, cancellationToken))
        {
            var started = clock.UtcNow;
            var problem = await mail.ReadAsync(server, async (reader, ct) =>
            {
                foreach (var folder in Folders)
                {
                    if (!await ReadFolderAsync(reader, mailbox, folder, started, ct))
                    {
                        return;
                    }
                }
            }, cancellationToken);
            await store.SetCheckedAsync(mailbox.Id, started, problem);
        }

        return await mailboxes.ReadAsync(cancellationToken);
    }

    /// <returns>False: stop, another check is at it or the mailbox is gone.</returns>
    private async Task<bool> ReadFolderAsync(IMailReader reader, Mailbox mailbox, MailFolderKind folder, DateTime started, CancellationToken ct)
    {
        if (await reader.OpenAsync(folder, ct) is not { } state)
        {
            return true;
        }

        var oldest = started.AddDays(-FirstLookDays);
        var firstSince = await store.GetFirstSentAsync(mailbox.UserId, ct) is not { } first ? started : first > oldest ? first : oldest;
        var position = await store.OpenPositionAsync(mailbox, folder, state.UidValidity, firstSince, ct);

        // Without a number to go on from, the date says where to begin.
        var since = position.LastUid == 0 ? position.CheckedUtc - ClockMargin : (DateTime?)null;
        foreach (var uids in (await reader.FindAsync(position.LastUid, since, ct)).Chunk(BatchSize))
        {
            var kept = new List<SortedMail>();
            var headers = (await reader.ReadHeadersAsync(uids, ct)).Where(m => since is null || m.ArrivedUtc >= since).ToList();
            foreach (var found in await SortAsync(headers, mailbox, folder, ct))
            {
                if (await CompleteAsync(reader, found, mailbox.UserId, ct) is { } complete)
                {
                    kept.Add(complete);
                }
            }

            if (!await store.AdvanceAsync(position, uids[^1], null, () => recorder.SaveAsync(mailbox, kept, ct), ct))
            {
                return false;
            }
        }

        return await store.AdvanceAsync(position, state.LastUid, started, () => Task.CompletedTask, ct);
    }

    // ---- Which ones -------------------------------------------------------------------------------------------------

    private async Task<List<SortedMail>> SortAsync(List<FoundMail> found, Mailbox mailbox, MailFolderKind folder, CancellationToken ct)
    {
        var me = mailbox.EmailAddress.ToLowerInvariant();
        var ids = found.SelectMany(m => m.Headers.Answers.Append(m.Headers.MessageId)).OfType<string>().Distinct().ToList();
        var sent = (await store.FindSentAsync(mailbox.UserId, ids, ct))
            .SelectMany(e => new[] { e.MessageId, e.ServerMessageId }.OfType<string>().Select(id => (id, e)))
            .GroupBy(x => x.id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().e, StringComparer.Ordinal);
        var received = (await store.FindReceivedAsync(mailbox.UserId, ids, ct)).ToDictionary(r => r.MessageKey, StringComparer.Ordinal);

        var addresses = found.SelectMany(m => folder == MailFolderKind.Sent ? m.Headers.To : m.Headers.FromAddress is { } from ? [from] : []).Distinct().ToList();
        var contacts = await store.FindContactsAsync(addresses, ct);

        var sorted = new List<SortedMail>();
        foreach (var mail in found)
        {
            var h = mail.Headers;
            if (h.MessageId is { } id && (received.ContainsKey(id) || sent.ContainsKey(id)))
            {
                continue; // saved before, or sent from here
            }

            var one = folder == MailFolderKind.Sent ? await SortSentAsync(mail, mailbox, sent, received, contacts, ct)
                : h.FromAddress == me ? null
                : await SortReceivedAsync(mail, mailbox, folder, sent, contacts, ct);
            if (one is not null)
            {
                sorted.Add(one);
            }
        }

        return sorted;
    }

    private async Task<SortedMail?> SortReceivedAsync(
        FoundMail mail, Mailbox mailbox, MailFolderKind folder, Dictionary<string, SentEmail> sent, ILookup<string, MailContact> contacts, CancellationToken ct)
    {
        var h = mail.Headers;
        var answered = h.Answers.Select(id => sent.GetValueOrDefault(id)).FirstOrDefault(e => e is { Kind: EmailKind.Message });
        if (folder == MailFolderKind.Spam && answered is null)
        {
            return null;
        }

        if (h.IsDeliveryReport)
        {
            return new SortedMail(mail, MailKind.Undelivered, new MailOwner(null), answered);
        }

        if (h.FromAddress is not { } from)
        {
            return null;
        }

        var to = answered is null ? null : await recorder.LiveContactAsync(answered.CompanyId, answered.PersonId, ct);
        var owner = MailMatch.Decide(
            to, string.Equals(answered?.ToAddress, from, StringComparison.OrdinalIgnoreCase), [.. contacts[from]],
            contacts[from].Count() > 1 ? await store.GetWrittenToAsync(mailbox.UserId, from, ct) : []);
        var isAutomatic = AutomaticMail.Is(h);
        return owner is null || (isAutomatic && owner.Contact is null) ? null
            : new SortedMail(mail, isAutomatic ? MailKind.Automatic : MailKind.Reply, owner, answered);
    }

    // What the user wrote in another program. Only when it went to the contact: a conversation forwarded to somebody else is not contact.
    private async Task<SortedMail?> SortSentAsync(
        FoundMail mail, Mailbox mailbox, Dictionary<string, SentEmail> sent, Dictionary<string, ReceivedEmail> received, ILookup<string, MailContact> contacts, CancellationToken ct)
    {
        var h = mail.Headers;
        if (h.To.Count == 0 || AutomaticMail.Is(h))
        {
            return null;
        }

        if (await store.FindSentCopyAsync(mailbox.UserId, h.To, h.Subject, mail.ArrivedUtc, ct) is { } ours)
        {
            if (h.MessageId is { } other)
            {
                ours.KnownAs(other);
                await uow.SaveChangesAsync(ct);
            }

            return null;
        }

        var theirs = h.Answers.Select(id => received.GetValueOrDefault(id)).FirstOrDefault(r => r is not null);
        var before = h.Answers.Select(id => sent.GetValueOrDefault(id)).FirstOrDefault(e => e is { Kind: EmailKind.Message });
        var (thread, address) = theirs is not null
            ? (await recorder.LiveContactAsync(theirs.CompanyId, theirs.PersonId, ct), theirs.FromAddress)
            : before is not null ? (await recorder.LiveContactAsync(before.CompanyId, before.PersonId, ct), before.ToAddress.ToLowerInvariant()) : (null, null);
        if (thread is not null && address is not null && h.To.Contains(address))
        {
            return new SortedMail(mail, MailKind.SentElsewhere, new MailOwner(thread), before, theirs, address);
        }

        foreach (var to in h.To)
        {
            var known = contacts[to].ToList();
            var owner = MailMatch.Decide(null, false, known, known.Count > 1 ? await store.GetWrittenToAsync(mailbox.UserId, to, ct) : []);
            if (owner is not null)
            {
                return new SortedMail(mail, MailKind.SentElsewhere, owner, before, theirs, to);
            }
        }

        return null;
    }

    // ---- The rest of it ---------------------------------------------------------------------------------------------

    private async Task<SortedMail?> CompleteAsync(IMailReader reader, SortedMail mail, Guid userId, CancellationToken ct)
    {
        if (mail.Kind != MailKind.Undelivered)
        {
            return mail with { Text = await reader.ReadTextAsync(mail.Found.Uid, ct) };
        }

        // Some servers name our message only inside the report. Without our message in it, or while they still try, it is ignored.
        if (await reader.ReadReportAsync(mail.Found.Uid, ct) is not { IsPermanent: true } report)
        {
            return null;
        }

        var sent = mail.Sent;
        if (sent is null && report.MessageIds.Count > 0)
        {
            sent = (await store.FindSentAsync(userId, report.MessageIds, ct)).FirstOrDefault(e => e.Kind == EmailKind.Message);
        }

        return sent is null ? null : mail with { Sent = sent, Report = report };
    }

    /// <summary>The Message-ID, or a fingerprint for a message without one.</summary>
    public static string KeyOf(FoundMail mail)
    {
        var h = mail.Headers;
        return h.MessageId is { Length: > 0 and <= ReceivedEmail.KeyMaxLength } id
            ? id
            : "sha256:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{h.MessageId}\n{h.FromAddress}\n{string.Join(',', h.To)}\n{h.Subject}\n{mail.ArrivedUtc:O}")));
    }
}

/// <summary>A message that is worth keeping, and why.</summary>
/// <param name="Sent">Our message that it answers or is about.</param>
/// <param name="Theirs">For what the user sent elsewhere: the message of theirs that it answers.</param>
/// <param name="Address">For what the user sent elsewhere: the contact's address.</param>
public sealed record SortedMail(
    FoundMail Found, MailKind Kind, MailOwner Owner, SentEmail? Sent, ReceivedEmail? Theirs = null, string? Address = null, MailText? Text = null, DeliveryReport? Report = null)
{
    public override string ToString() => nameof(SortedMail);
}

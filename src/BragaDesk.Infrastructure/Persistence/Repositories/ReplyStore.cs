using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Email;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

public sealed class ReplyStore(AppDbContext db) : IReplyStore
{
    // An email of ours in the Sent folder under another id: servers save it within moments.
    private static readonly TimeSpan CopyWithin = TimeSpan.FromMinutes(15);

    // ---- How far it was read ----------------------------------------------------------------------------------------

    // Of every account: this runs on its own, for nobody signed in, and hands back ids only.
    public async Task<IReadOnlyList<(Guid AccountId, Guid UserId)>> GetReadersAsync(CancellationToken cancellationToken) =>
        (await db.Mailboxes.IgnoreQueryFilters([QueryFilterNames.Tenant]).AsNoTracking()
            .Where(m => m.ProtectedPassword != null && m.ImapHost != null && db.Users.Any(u => u.Id == m.UserId && u.DeactivatedUtc == null))
            .OrderBy(m => m.Id)
            .Select(m => new { m.AccountId, m.UserId })
            .ToListAsync(cancellationToken))
        .ConvertAll(m => (m.AccountId, m.UserId));

    public Task<DateTime?> GetFirstSentAsync(Guid userId, CancellationToken cancellationToken) =>
        db.SentEmails.Where(e => e.UserId == userId && e.Kind == EmailKind.Message && e.Status == EmailStatus.Sent)
            .MinAsync(e => (DateTime?)e.StartedUtc, cancellationToken);

    public async Task<MailPosition> OpenPositionAsync(
        Mailbox mailbox, MailFolderKind folder, long uidValidity, DateTime firstSinceUtc, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockMailboxAsync(mailbox.Id, cancellationToken);
        var position = await FreshPositionAsync(mailbox.Id, folder, cancellationToken);
        if (position is null)
        {
            position = MailPosition.Create(mailbox.AccountId, mailbox.Id, folder, uidValidity, firstSinceUtc);
            db.MailPositions.Add(position);
        }
        else if (position.UidValidity != uidValidity)
        {
            position.StartOver(uidValidity);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return position;
    }

    public async Task<bool> AdvanceAsync(MailPosition read, long toUid, DateTime? finishedUtc, Func<Task> work, CancellationToken cancellationToken)
    {
        var (validity, from) = (read.UidValidity, read.LastUid);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The mailbox's row is what checks, sending and disconnecting all wait for.
        if (!await LockMailboxAsync(read.MailboxId, cancellationToken)
            || await FreshPositionAsync(read.MailboxId, read.Folder, cancellationToken) is not { } now
            || now.UidValidity != validity || now.LastUid != from)
        {
            return false;
        }

        await work();
        now.MoveTo(toUid);
        if (finishedUtc is { } finished)
        {
            now.Finish(finished);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public Task ForgetPositionsAsync(Guid mailboxId, CancellationToken cancellationToken) =>
        db.MailPositions.Where(p => p.MailboxId == mailboxId).ExecuteDeleteAsync(cancellationToken);

    public async Task SetCheckedAsync(Guid mailboxId, DateTime startedUtc, MailProblem? problem)
    {
        // A batch that was given up may have left changes behind: they must not be saved later, nor be read as if they were.
        db.ChangeTracker.Clear();
        var last = await db.Mailboxes.Where(m => m.Id == mailboxId).Select(m => m.LastCheckedUtc).FirstOrDefaultAsync();
        DateTime? now = problem is null ? startedUtc : last;
        await db.Mailboxes.Where(m => m.Id == mailboxId)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.CheckProblem, problem).SetProperty(m => m.LastCheckedUtc, now));
    }

    /// <returns>False: it was disconnected.</returns>
    private async Task<bool> LockMailboxAsync(Guid id, CancellationToken ct) =>
        (await db.Mailboxes.FromSql($"""SELECT * FROM "Mailboxes" WHERE "Id" = {id} FOR UPDATE""").AsNoTracking()
            .Select(m => m.ProtectedPassword).ToListAsync(ct)) is [not null];

    // Read again even when this context already holds it: another check may have moved it.
    private async Task<MailPosition?> FreshPositionAsync(Guid mailboxId, MailFolderKind folder, CancellationToken ct)
    {
        var position = await db.MailPositions.FirstOrDefaultAsync(p => p.MailboxId == mailboxId && p.Folder == folder, ct);
        if (position is not null)
        {
            await db.Entry(position).ReloadAsync(ct);
        }

        return position is null || db.Entry(position).State == EntityState.Detached ? null : position;
    }

    // ---- What a message belongs to ----------------------------------------------------------------------------------

    public async Task<IReadOnlyList<SentEmail>> FindSentAsync(Guid userId, IReadOnlyCollection<string> messageIds, CancellationToken cancellationToken) =>
        messageIds.Count == 0
            ? []
            : await db.SentEmails.AsNoTracking()
                .Where(e => e.UserId == userId && (messageIds.Contains(e.MessageId) || (e.ServerMessageId != null && messageIds.Contains(e.ServerMessageId))))
                .ToListAsync(cancellationToken);

    public async Task<SentEmail?> FindSentCopyAsync(
        Guid userId, IReadOnlyCollection<string> to, string subject, DateTime arrivedUtc, CancellationToken cancellationToken)
    {
        var (from, until) = (arrivedUtc - CopyWithin, arrivedUtc + CopyWithin);
        var title = subject.Trim();
        return await db.SentEmails
            .Where(e => e.UserId == userId && e.Status != EmailStatus.Failed && e.ServerMessageId == null
                && e.StartedUtc >= from && e.StartedUtc <= until && to.Contains(e.ToAddress.ToLower()) && e.Subject == title)
            .OrderBy(e => e.StartedUtc)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<SentEmail?> GetSentAsync(Guid id, CancellationToken cancellationToken) => db.SentEmails.FirstOrDefaultAsync(e => e.Id == id, cancellationToken);

    public async Task<IReadOnlyList<ReceivedEmail>> FindReceivedAsync(Guid userId, IReadOnlyCollection<string> messageKeys, CancellationToken cancellationToken) =>
        messageKeys.Count == 0
            ? []
            : await db.ReceivedEmails.Where(r => r.UserId == userId && messageKeys.Contains(r.MessageKey)).ToListAsync(cancellationToken);

    public async Task<ILookup<string, MailContact>> FindContactsAsync(IReadOnlyCollection<string> addresses, CancellationToken cancellationToken)
    {
        var found = new List<(string Address, MailContact Contact)>();
        if (addresses.Count > 0)
        {
            var people = await db.People.AsNoTracking()
                .Where(p => p.Email != null && addresses.Contains(p.Email.ToLower()))
                .Select(p => new { p.Id, p.CompanyId, p.Email })
                .ToListAsync(cancellationToken);
            var companies = await db.Companies.AsNoTracking()
                .Where(c => c.Email != null && addresses.Contains(c.Email.ToLower()))
                .Select(c => new { c.Id, c.Email })
                .ToListAsync(cancellationToken);
            found.AddRange(people.Select(p => (p.Email!.ToLowerInvariant(), new MailContact(p.CompanyId, p.Id))));
            found.AddRange(companies.Select(c => (c.Email!.ToLowerInvariant(), new MailContact(c.Id, null))));
        }

        return found.ToLookup(f => f.Address, f => f.Contact, StringComparer.Ordinal);
    }

    public async Task<IReadOnlyList<MailContact>> GetWrittenToAsync(Guid userId, string address, CancellationToken cancellationToken)
    {
        var sent = await db.SentEmails.AsNoTracking()
            .Where(e => e.UserId == userId && e.Kind == EmailKind.Message && e.Status == EmailStatus.Sent && e.ToAddress.ToLower() == address)
            .Select(e => new { e.CompanyId, e.PersonId })
            .Distinct()
            .ToListAsync(cancellationToken);

        // As the contact is now: a person may have been written to before they had a company.
        var ids = sent.Select(s => s.PersonId).OfType<Guid>().Distinct().ToList();
        var companyOf = await db.People.Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.CompanyId, cancellationToken);
        return sent.Select(s => s.PersonId is { } p ? new MailContact(companyOf.GetValueOrDefault(p), p) : new MailContact(s.CompanyId, null)).Distinct().ToList();
    }

    public async Task<IReadOnlyList<TaskItem>> GetFollowUpsAsync(
        Guid? companyId, IReadOnlyCollection<Guid> personIds, DateTime beforeUtc, CancellationToken cancellationToken) =>
        await db.Tasks
            .Where(t => t.IsFollowUp && t.CompletedUtc == null && t.CreatedUtc <= beforeUtc
                && ((t.PersonId != null && personIds.Contains(t.PersonId.Value)) || (t.PersonId == null && t.CompanyId != null && t.CompanyId == companyId)))
            .ToListAsync(cancellationToken);

    public void Add(ReceivedEmail received) => db.ReceivedEmails.Add(received);

    // ---- Reading ----------------------------------------------------------------------------------------------------

    public Task<ReceivedEmail?> GetOwnAsync(Guid userId, Guid id, CancellationToken cancellationToken) =>
        db.ReceivedEmails.FirstOrDefaultAsync(r => r.UserId == userId && r.Id == id, cancellationToken);

    public async Task<IReadOnlyList<ReceivedEmail>> GetNewsAsync(Guid userId, int take, CancellationToken cancellationToken) =>
        await db.ReceivedEmails.AsNoTracking()
            .Where(r => r.UserId == userId && (r.SeenUtc == null || r.Question != null))
            .OrderByDescending(r => r.OccurredUtc).ThenByDescending(r => r.Id)
            .Take(take)
            .ToListAsync(cancellationToken);

    public Task<int> CountUnseenAsync(Guid userId, CancellationToken cancellationToken) =>
        db.ReceivedEmails.CountAsync(r => r.UserId == userId && (r.SeenUtc == null || r.Question != null), cancellationToken);

    public Task<int> CountSavedAsync(Guid userId, CancellationToken cancellationToken) =>
        db.ReceivedEmails.CountAsync(r => r.UserId == userId && r.ErasedUtc == null, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, ReceivedEmail>> GetByActivityAsync(
        Guid userId, IReadOnlyCollection<Guid> activityIds, CancellationToken cancellationToken) =>
        activityIds.Count == 0
            ? new Dictionary<Guid, ReceivedEmail>()
            : await db.ReceivedEmails.AsNoTracking()
                .Where(r => r.UserId == userId && r.ActivityId != null && activityIds.Contains(r.ActivityId.Value))
                .ToDictionaryAsync(r => r.ActivityId!.Value, cancellationToken);

    public async Task EraseAllAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken)
    {
        foreach (var received in await db.ReceivedEmails.Where(r => r.UserId == userId && r.ErasedUtc == null).ToListAsync(cancellationToken))
        {
            received.Erase(utcNow);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}

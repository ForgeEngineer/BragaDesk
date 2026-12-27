using BragaDesk.Application.Common.Diagnostics;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Messages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

public sealed class EmailStore(AppDbContext db, ITenantContext tenant, ILogger<EmailStore> logger) : IEmailStore
{
    // The email is out: a short trouble with the database must not cost its record.
    private static readonly TimeSpan[] Waits = [TimeSpan.FromMilliseconds(200), TimeSpan.FromSeconds(1)];

    public Task<Mailbox?> GetMailboxAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Mailboxes.FirstOrDefaultAsync(m => m.UserId == userId, cancellationToken);

    public void AddMailbox(Mailbox mailbox) => db.Mailboxes.Add(mailbox);

    public Task<SentEmail?> FindByKeyAsync(Guid userId, Guid key, CancellationToken cancellationToken) =>
        db.SentEmails.AsNoTracking().FirstOrDefaultAsync(e => e.UserId == userId && e.Key == key, cancellationToken);

    public Task<SentEmail?> GetOwnAsync(Guid userId, Guid id, CancellationToken cancellationToken) =>
        db.SentEmails.AsNoTracking().FirstOrDefaultAsync(e => e.UserId == userId && e.Id == id, cancellationToken);

    public Task<SentEmail?> GetReadableAsync(Guid userId, Guid id, CancellationToken cancellationToken) =>
        db.SentEmails.AsNoTracking().FirstOrDefaultAsync(
            e => e.Id == id && (e.UserId == userId || (e.ActivityId != null && db.Activities.Any(a => a.Id == e.ActivityId))), cancellationToken);

    public async Task<IReadOnlyList<SentEmail>> GetUnknownAsync(Guid userId, CancellationToken cancellationToken) =>
        await db.SentEmails.AsNoTracking()
            .Where(e => e.UserId == userId && e.Kind == EmailKind.Message && e.Status == EmailStatus.Unknown && e.AcceptedUtc == null)
            .OrderBy(e => e.StartedUtc).ThenBy(e => e.Id)
            .Take(20)
            .ToListAsync(cancellationToken);

    public Task<int> CountSinceAsync(Guid userId, DateTime sinceUtc, CancellationToken cancellationToken) =>
        db.SentEmails.CountAsync(e => e.UserId == userId && e.StartedUtc >= sinceUtc && e.Status != EmailStatus.Failed, cancellationToken);

    public async Task<EmailHistory> GetHistoryAsync(Guid? companyId, Guid? personId, string? toAddress, CancellationToken cancellationToken)
    {
        var contact = db.Activities.Where(a => !a.IsImported && !a.IsNoContact
            && (personId != null ? a.PersonId == personId : a.CompanyId == companyId && a.PersonId == null));
        var replied = await contact.AnyAsync(a => a.Direction == ActivityDirection.Inbound, cancellationToken);

        // Only what this user sent: teammates are asked about by name (ContactQuestions). When it is not known who it was, it
        // counts only while there is nobody else it could have been.
        var me = tenant.UserId;
        var logged = await contact
            .Where(a => a.Type == ActivityType.Email && a.Direction == ActivityDirection.Outbound)
            .Where(a => a.ByUserId == me || (a.ByUserId == null && db.Users.Count(u => u.AccountId == tenant.AccountId) < 2))
            .MaxAsync(a => (DateTime?)a.OccurredUtc, cancellationToken);

        // Also the ones not on the timeline: still on their way, of unknown outcome, or to the same address under another name.
        var address = toAddress?.ToLowerInvariant();
        var sent = await db.SentEmails
            .Where(e => e.UserId == me && e.Kind == EmailKind.Message && e.Status != EmailStatus.Failed && e.BouncedUtc == null
                && ((personId != null && e.PersonId == personId) || e.ToAddress.ToLower() == address))
            .MaxAsync(e => (DateTime?)e.StartedUtc, cancellationToken);
        return new EmailHistory(replied, logged is null || sent > logged ? sent : logged);
    }

    public async Task<bool> IsDoNotContactAsync(Guid? companyId, Guid? personId, string address, CancellationToken cancellationToken)
    {
        var wanted = address.ToLowerInvariant();
        return await db.Companies.AnyAsync(c => c.DoNotContact && (c.Id == companyId || c.Email!.ToLower() == wanted), cancellationToken)
            || await db.People.AnyAsync(
                p => (p.Id == personId || p.Email!.ToLower() == wanted) && (p.DoNotContact || db.Companies.Any(c => c.Id == p.CompanyId && c.DoNotContact)), cancellationToken);
    }

    public async Task<Result<T>> RunExclusiveAsync<T>(Guid mailboxId, Func<Task<Result<T>>> work, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Writes the row unchanged only to lock it: whoever sends from this mailbox at the same time waits here.
        await db.Mailboxes.Where(m => m.Id == mailboxId)
            .ExecuteUpdateAsync(set => set.SetProperty(m => m.UpdatedUtc, m => m.UpdatedUtc), cancellationToken);

        var result = await work();
        if (result.IsSuccess)
        {
            // Not cancellable: half-way, nobody would know whether it was saved.
            await db.SaveChangesAsync(CancellationToken.None);
            await transaction.CommitAsync(CancellationToken.None);
        }

        return result;
    }

    public Task<SentEmail?> LockAsync(Guid id, CancellationToken cancellationToken) => Locked(id).FirstOrDefaultAsync(cancellationToken);

    public void Add(SentEmail email) => db.SentEmails.Add(email);

    public Task<bool> TryChangeAsync(Guid id, Action<SentEmail> change) => TryAsync(id, email =>
    {
        change(email);
        return Task.CompletedTask;
    });

    public Task<bool> TryRecordAsync(Guid id) => TryAsync(id, async email =>
    {
        // By id within the email's own account, deleted ones included: it was sent to them all the same.
        var company = await db.Companies.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.AccountId == email.AccountId && c.Id == email.CompanyId)
            .Select(c => new { c.Name, c.DoNotContact, c.IsDeleted })
            .FirstOrDefaultAsync();
        var person = await db.People.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.AccountId == email.AccountId && p.Id == email.PersonId)
            .Select(p => new { p.Name, p.DoNotContact, p.IsDeleted, ItsCompanyIs = db.Companies.IgnoreQueryFilters().Any(c => c.Id == p.CompanyId && c.DoNotContact) })
            .FirstOrDefaultAsync();

        // Opted out or deleted while it was on its way: no reminder to write to them again.
        var mayFollowUp = company is not ({ DoNotContact: true } or { IsDeleted: true })
            && person is not ({ DoNotContact: true } or { IsDeleted: true } or { ItsCompanyIs: true });
        var (activity, followUp) = email.Record(person?.Name ?? company?.Name ?? email.ToName, mayFollowUp);
        if (activity is not null)
        {
            db.Activities.Add(activity);
            await FirstContact.TakeChargeAsync(db, activity, CancellationToken.None);
        }

        if (followUp is not null)
        {
            db.Tasks.Add(followUp);
        }

        if (activity is not null)
        {
            await MarkObservationAsync(email, person?.Name);
        }
    });

    // Only the text that went out: one written since then is new, and still unused.
    private async Task MarkObservationAsync(SentEmail email, string? personName)
    {
        var companyId = email.CompanyId
            ?? await db.People.IgnoreQueryFilters().Where(p => p.AccountId == email.AccountId && p.Id == email.PersonId).Select(p => p.CompanyId).FirstOrDefaultAsync();
        ObservedEntity? about = companyId is { } id
            ? await db.Companies.FromSql($"""SELECT * FROM "Companies" WHERE "Id" = {id} FOR UPDATE""").IgnoreQueryFilters().FirstOrDefaultAsync(c => c.AccountId == email.AccountId)
            : await db.People.FromSql($"""SELECT * FROM "People" WHERE "Id" = {email.PersonId} FOR UPDATE""").IgnoreQueryFilters().FirstOrDefaultAsync(p => p.AccountId == email.AccountId);
        if (about is not null && ObservationRules.IsIn(about.Observation, email.Subject, email.Body))
        {
            about.UseObservation(email.AcceptedUtc ?? email.StartedUtc, MessageText.FirstName(personName));
        }
    }

    // Of every account: this runs on its own, for nobody signed in, and hands back ids only.
    public async Task<(IReadOnlyList<Guid> Unrecorded, IReadOnlyList<Guid> Abandoned)> GetUnfinishedAsync(DateTime startedBeforeUtc, CancellationToken cancellationToken)
    {
        var open = await db.SentEmails.IgnoreQueryFilters([QueryFilterNames.Tenant]).AsNoTracking()
            .Where(e => (e.Status == EmailStatus.Sending || e.Status == EmailStatus.Unknown)
                && (e.AcceptedUtc != null || (e.Status == EmailStatus.Sending && e.CreatedUtc < startedBeforeUtc)))
            .OrderBy(e => e.Id)
            .Select(e => new { e.Id, Accepted = e.AcceptedUtc != null })
            .Take(500)
            .ToListAsync(cancellationToken);
        return (open.Where(e => e.Accepted).Select(e => e.Id).ToList(), open.Where(e => !e.Accepted).Select(e => e.Id).ToList());
    }

    private IQueryable<SentEmail> Locked(Guid id) => db.SentEmails.FromSql($"""SELECT * FROM "SentEmails" WHERE "Id" = {id} FOR UPDATE""");

    private async Task<bool> TryAsync(Guid id, Func<SentEmail, Task> work)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                // Whatever was read before is old: only what the lock gives counts.
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync();

                // The tenant filter is lifted because recovery runs for nobody signed in. The id never comes from outside.
                if (await Locked(id).IgnoreQueryFilters([QueryFilterNames.Tenant]).FirstOrDefaultAsync() is not { } email)
                {
                    return false;
                }

                await work(email);
                await db.SaveChangesAsync();
                await transaction.CommitAsync();
                return true;
            }
            catch (Exception ex)
            {
                logger.LogError("Email {EmailId} could not be updated (attempt {Attempt}): {Exception}", id, attempt + 1, SafeException.Describe(ex));
                db.ChangeTracker.Clear();
                if (attempt == Waits.Length)
                {
                    return false;
                }

                await Task.Delay(Waits[attempt]);
            }
        }
    }
}

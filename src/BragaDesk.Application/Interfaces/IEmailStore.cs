using BragaDesk.Application.Common.Results;
using BragaDesk.Domain.Entities;

namespace BragaDesk.Application.Interfaces;

/// <param name="HasReplied">They contacted us at least once.</param>
/// <param name="LastEmailedUtc">The user's last email to them, logged or sent from here; also one still on its way or with an unknown outcome.</param>
public sealed record EmailHistory(bool HasReplied, DateTime? LastEmailedUtc);

/// <summary>
/// Mailboxes and sent emails. Everything a user can ask for takes the user's id as well: a mailbox belongs to one person, not to
/// the account.
/// </summary>
public interface IEmailStore
{
    /// <summary>The user's mailbox, tracked for changes.</summary>
    Task<Mailbox?> GetMailboxAsync(Guid userId, CancellationToken cancellationToken);

    void AddMailbox(Mailbox mailbox);

    Task<SentEmail?> FindByKeyAsync(Guid userId, Guid key, CancellationToken cancellationToken);

    Task<SentEmail?> GetOwnAsync(Guid userId, Guid id, CancellationToken cancellationToken);

    /// <summary>An email someone may read: their own, or one whose activity is on the account's timeline.</summary>
    Task<SentEmail?> GetReadableAsync(Guid userId, Guid id, CancellationToken cancellationToken);

    /// <summary>The user's messages with an unknown outcome, oldest first.</summary>
    Task<IReadOnlyList<SentEmail>> GetUnknownAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>How many count toward the limit since then: all but the failed ones.</summary>
    Task<int> CountSinceAsync(Guid userId, DateTime sinceUtc, CancellationToken cancellationToken);

    /// <summary>With a person, only what is linked to them; otherwise what is linked to the company itself.</summary>
    Task<EmailHistory> GetHistoryAsync(Guid? companyId, Guid? personId, string? toAddress, CancellationToken cancellationToken);

    /// <summary>
    /// True when the company, the person or their company is Do Not Contact now, or anyone else with this address. Always read from
    /// the database: it may have changed since they were loaded.
    /// </summary>
    Task<bool> IsDoNotContactAsync(Guid? companyId, Guid? personId, string address, CancellationToken cancellationToken);

    /// <summary>One at a time per mailbox, in one transaction: kept only when the work succeeds.</summary>
    Task<Result<T>> RunExclusiveAsync<T>(Guid mailboxId, Func<Task<Result<T>>> work, CancellationToken cancellationToken);

    /// <summary>Inside a transaction: the email, locked and read again.</summary>
    Task<SentEmail?> LockAsync(Guid id, CancellationToken cancellationToken);

    void Add(SentEmail email);

    /// <summary>
    /// Changes one email in a transaction of its own, whoever is signed in (also nobody: see <c>EmailRecovery</c>), so
    /// <paramref name="id"/> must come from our own code. False when it could not be saved; that is logged, never thrown.
    /// </summary>
    Task<bool> TryChangeAsync(Guid id, Action<SentEmail> change);

    /// <summary>It was sent: status, activity and follow-up task in one transaction. Recording twice changes nothing. False as above.</summary>
    Task<bool> TryRecordAsync(Guid id);

    /// <summary>
    /// Of every account: emails the server took but that were never recorded, and those still "sending" that were started before
    /// <paramref name="startedBeforeUtc"/>, so nobody is waiting for them any more.
    /// </summary>
    Task<(IReadOnlyList<Guid> Unrecorded, IReadOnlyList<Guid> Abandoned)> GetUnfinishedAsync(DateTime startedBeforeUtc, CancellationToken cancellationToken);
}

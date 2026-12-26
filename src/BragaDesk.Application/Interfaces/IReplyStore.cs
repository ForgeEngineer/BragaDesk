using BragaDesk.Domain.Email;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Application.Interfaces;

/// <summary>
/// Messages found in mailboxes, and how far each folder was read. Whatever a user can ask for takes their id as well: a mailbox
/// belongs to one person, not to the account.
/// </summary>
public interface IReplyStore
{
    // ---- How far it was read

    /// <summary>Of every account: whose mailbox is connected and has an incoming server. For the check that runs by itself.</summary>
    Task<IReadOnlyList<(Guid AccountId, Guid UserId)>> GetReadersAsync(CancellationToken cancellationToken);

    /// <summary>When the user's first message to a customer went out.</summary>
    Task<DateTime?> GetFirstSentAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The folder's position: a new one that starts at <paramref name="firstSinceUtc"/>, or started over when the server's numbers changed.</summary>
    Task<MailPosition> OpenPositionAsync(Mailbox mailbox, MailFolderKind folder, long uidValidity, DateTime firstSinceUtc, CancellationToken cancellationToken);

    /// <summary>
    /// Saves what <paramref name="work"/> adds and moves the position on, both or neither, one check at a time per mailbox. False,
    /// with nothing saved, when another check was faster or the mailbox was disconnected in the meantime.
    /// </summary>
    Task<bool> AdvanceAsync(MailPosition read, long toUid, DateTime? finishedUtc, Func<Task> work, CancellationToken cancellationToken);

    /// <summary>Other mail settings: every folder starts from the beginning.</summary>
    Task ForgetPositionsAsync(Guid mailboxId, CancellationToken cancellationToken);

    Task SetCheckedAsync(Guid mailboxId, DateTime startedUtc, MailProblem? problem);

    // ---- What a message belongs to

    /// <summary>The user's own emails with one of these ids, ours or the server's.</summary>
    Task<IReadOnlyList<SentEmail>> FindSentAsync(Guid userId, IReadOnlyCollection<string> messageIds, CancellationToken cancellationToken);

    /// <summary>An email of ours that a server gave another id: the same address and subject, at about the same time. Tracked.</summary>
    Task<SentEmail?> FindSentCopyAsync(Guid userId, IReadOnlyCollection<string> to, string subject, DateTime arrivedUtc, CancellationToken cancellationToken);

    Task<SentEmail?> GetSentAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Tracked.</summary>
    Task<IReadOnlyList<ReceivedEmail>> FindReceivedAsync(Guid userId, IReadOnlyCollection<string> messageKeys, CancellationToken cancellationToken);

    /// <summary>Live contacts with exactly these addresses (lower case).</summary>
    Task<ILookup<string, MailContact>> FindContactsAsync(IReadOnlyCollection<string> addresses, CancellationToken cancellationToken);

    Task<IReadOnlyList<MailContact>> GetWrittenToAsync(Guid userId, string address, CancellationToken cancellationToken);

    /// <summary>Open follow-up reminders about these very contacts, made before <paramref name="beforeUtc"/>. Tracked.</summary>
    Task<IReadOnlyList<TaskItem>> GetFollowUpsAsync(Guid? companyId, IReadOnlyCollection<Guid> personIds, DateTime beforeUtc, CancellationToken cancellationToken);

    void Add(ReceivedEmail received);

    // ---- Reading

    /// <summary>Tracked.</summary>
    Task<ReceivedEmail?> GetOwnAsync(Guid userId, Guid id, CancellationToken cancellationToken);

    /// <summary>What the user has not seen yet, or has to answer a question about; newest first.</summary>
    Task<IReadOnlyList<ReceivedEmail>> GetNewsAsync(Guid userId, int take, CancellationToken cancellationToken);

    Task<int> CountUnseenAsync(Guid userId, CancellationToken cancellationToken);

    Task<int> CountSavedAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>The user's messages behind these activities.</summary>
    Task<IReadOnlyDictionary<Guid, ReceivedEmail>> GetByActivityAsync(Guid userId, IReadOnlyCollection<Guid> activityIds, CancellationToken cancellationToken);

    /// <summary>Removes what every saved message of the user says.</summary>
    Task EraseAllAsync(Guid userId, DateTime utcNow, CancellationToken cancellationToken);
}

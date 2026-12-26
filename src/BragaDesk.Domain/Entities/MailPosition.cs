using BragaDesk.Domain.Common;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Domain.Entities;

/// <summary>
/// How far one folder of a mailbox has been read. A message's number (UID) only means something together with the folder's
/// <see cref="UidValidity"/>: when the server changes that, the numbers start over, and the last days are looked at again.
/// </summary>
public sealed class MailPosition : BaseEntity, IAccountOwned
{
    /// <summary>How far back to look again after the numbers changed. What was saved before is recognized by its id.</summary>
    public const int LookBackDays = 2;

    private MailPosition()
    {
    }

    public Guid AccountId { get; private set; }

    public Guid MailboxId { get; private set; }

    public MailFolderKind Folder { get; private set; }

    public long UidValidity { get; private set; }

    /// <summary>Everything up to this number was looked at.</summary>
    public long LastUid { get; private set; }

    /// <summary>Everything that arrived before this was looked at.</summary>
    public DateTime CheckedUtc { get; private set; }

    public static MailPosition Create(Guid accountId, Guid mailboxId, MailFolderKind folder, long uidValidity, DateTime readSinceUtc) => new()
    {
        AccountId = Guard.NotEmpty(accountId, nameof(AccountId)),
        MailboxId = Guard.NotEmpty(mailboxId, nameof(MailboxId)),
        Folder = Guard.Defined(folder, nameof(Folder)),
        UidValidity = uidValidity,
        CheckedUtc = Guard.Utc(readSinceUtc, nameof(CheckedUtc)),
    };

    /// <summary>The server's numbers are new ones.</summary>
    public void StartOver(long uidValidity) => (UidValidity, LastUid, CheckedUtc) = (uidValidity, 0, CheckedUtc.AddDays(-LookBackDays));

    public void MoveTo(long lastUid) => LastUid = Math.Max(LastUid, lastUid);

    /// <summary>The folder was read to its end, by a check that began then.</summary>
    public void Finish(DateTime startedUtc) => CheckedUtc = Guard.Utc(startedUtc, nameof(startedUtc));
}

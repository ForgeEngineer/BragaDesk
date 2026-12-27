using BragaDesk.Domain.Common;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Domain.Entities;

/// <summary>What is kept of a message: plain text only, at most so much, and only the names of its files.</summary>
/// <param name="NewText">What they wrote.</param>
/// <param name="EarlierText">The quoted older messages, hidden behind "Show earlier messages".</param>
/// <param name="IsCut">It was longer than what is kept.</param>
public sealed record MailText(string NewText, string? EarlierText, IReadOnlyList<string> Files, bool IsCut)
{
    public static MailText Empty { get; } = new(string.Empty, null, [], false);

    public override string ToString() => nameof(MailText);
}

/// <summary>
/// One message found in a user's own mailbox that belongs to a contact. Only its user may read it. Not user content, so no soft
/// delete; <see cref="Erase"/> removes everything they wrote and keeps the row, so the message is never taken for a new one.
/// </summary>
public sealed class ReceivedEmail : BaseEntity, IAccountOwned
{
    public const int KeyMaxLength = 320;
    public const int ReferencesMaxLength = 4_000;
    public const int SubjectMaxLength = 300;
    public const int TextMaxLength = 20_000;
    public const int FileNameMaxLength = 200;
    public const int FilesMax = 20;

    private ReceivedEmail()
    {
        MessageKey = Subject = NewText = string.Empty;
        Files = [];
        ClosedTaskIds = [];
    }

    public Guid AccountId { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>Its Message-ID, or a fingerprint when it has none. Unique per user: the same message is never saved twice.</summary>
    public string MessageKey { get; private set; }

    public MailKind Kind { get; private set; }

    public DateTime OccurredUtc { get; private set; }

    /// <summary>The other side: who wrote it, or for <see cref="MailKind.SentElsewhere"/> who it went to.</summary>
    public string? FromName { get; private set; }

    public string? FromAddress { get; private set; }

    public string Subject { get; private set; }

    /// <summary>The ids of the conversation, for answering in it.</summary>
    public string? References { get; private set; }

    public string NewText { get; private set; }

    public string? EarlierText { get; private set; }

    public IReadOnlyList<string> Files { get; private set; }

    public bool IsCut { get; private set; }

    public Guid? CompanyId { get; private set; }

    public Guid? PersonId { get; private set; }

    /// <summary>Our message that it answers, or that could not be delivered.</summary>
    public Guid? SentEmailId { get; private set; }

    public Guid? ActivityId { get; private set; }

    public MailQuestion? Question { get; private set; }

    /// <summary>Undelivered because the address doesn't work, and not because the mailbox is full or the message was refused.</summary>
    public bool IsWrongAddress { get; private set; }

    /// <summary>What their answer asks for; judged once, on the new text only.</summary>
    public Refusal Refusal { get; private set; }

    /// <summary>Do Not Contact was set because of it, on these; what "Undo" takes back.</summary>
    public Guid? OptedOutCompanyId { get; private set; }

    public Guid? OptedOutPersonId { get; private set; }

    public Guid[] ClosedTaskIds { get; private set; }

    /// <summary>Set by Do Not Contact, whether or not it was undone.</summary>
    public DateTime? OptedOutUtc { get; private set; }

    public DateTime? OptOutUndoneUtc { get; private set; }

    /// <summary>The user opened it, or it needs nobody's attention.</summary>
    public DateTime? SeenUtc { get; private set; }

    public DateTime? ErasedUtc { get; private set; }

    public bool CanUndoOptOut => OptedOutUtc is not null && OptOutUndoneUtc is null;

    public static ReceivedEmail Create(
        Guid accountId, Guid userId, string messageKey, MailKind kind, DateTime occurredUtc, string? fromName, string? fromAddress, string subject,
        string? references, MailText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new ReceivedEmail
        {
            AccountId = Guard.NotEmpty(accountId, nameof(AccountId)),
            UserId = Guard.NotEmpty(userId, nameof(UserId)),
            MessageKey = Guard.Text(messageKey, nameof(MessageKey), KeyMaxLength),
            Kind = Guard.Defined(kind, nameof(Kind)),
            OccurredUtc = Guard.Utc(occurredUtc, nameof(OccurredUtc)),
            FromName = Cut(fromName, FieldLengths.Name),
            FromAddress = Cut(fromAddress, FieldLengths.Email),
            Subject = Cut(subject, SubjectMaxLength) ?? string.Empty,
            References = Cut(references, ReferencesMaxLength),
            NewText = Cut(text.NewText, TextMaxLength) ?? string.Empty,
            EarlierText = Cut(text.EarlierText, TextMaxLength),
            Files = [.. text.Files.Select(f => Cut(f, FileNameMaxLength)).OfType<string>().Take(FilesMax)],
            IsCut = text.IsCut || text.NewText.Length > TextMaxLength || text.EarlierText?.Length > TextMaxLength,
            Refusal = Refusal.None,
        };
    }

    /// <summary>Whose it is. Null twice: not known yet.</summary>
    public void BelongsTo(Guid? companyId, Guid? personId)
    {
        CompanyId = Guard.OptionalId(companyId, nameof(CompanyId));
        PersonId = Guard.OptionalId(personId, nameof(PersonId));
    }

    public void Answers(Guid? sentEmailId) => SentEmailId = Guard.OptionalId(sentEmailId, nameof(SentEmailId));

    public void Undelivered(bool isWrongAddress) => IsWrongAddress = isWrongAddress;

    public void Judge(Refusal refusal) => Refusal = Guard.Defined(refusal, nameof(Refusal));

    public void Ask(MailQuestion question) => Question = Guard.Defined(question, nameof(Question));

    public void Answered() => Question = null;

    /// <summary>
    /// The timeline entry. Its words are ours: what they wrote, the subject too, stays in this row, which only the mailbox's
    /// user can read, which can be erased, and which the AI never sees.
    /// </summary>
    public Activity Log()
    {
        if (ActivityId is not null)
        {
            throw new DomainException("This message is on the timeline already.");
        }

        var (direction, words) = Kind switch
        {
            MailKind.Reply => (ActivityDirection.Inbound, SentEmailId is null ? "Wrote an email" : "Replied by email"),
            MailKind.Automatic => (ActivityDirection.Inbound, "Automatic reply"),
            MailKind.SentElsewhere => (ActivityDirection.Outbound, "Sent an email from another program"),
            _ => throw new DomainException("A delivery report is not on the timeline."),
        };
        var activity = Activity.Create(AccountId, ActivityType.Email, direction, OccurredUtc, words, CompanyId, PersonId, byUserId: UserId);
        if (Kind == MailKind.Automatic)
        {
            activity.MarkAsNoContact();
        }

        ActivityId = activity.Id;
        return activity;
    }

    /// <summary>Do Not Contact was set because of this message. Only what it changed is remembered.</summary>
    public void OptOut(Guid? companyId, Guid? personId, IEnumerable<Guid> closedTaskIds, DateTime utcNow)
    {
        (OptedOutCompanyId, OptedOutPersonId, ClosedTaskIds) = (companyId, personId, [.. closedTaskIds]);
        (OptedOutUtc, OptOutUndoneUtc) = (Guard.Utc(utcNow, nameof(utcNow)), null);
    }

    public void UndoOptOut(DateTime utcNow)
    {
        if (!CanUndoOptOut)
        {
            throw new DomainException("There is nothing to undo.");
        }

        OptOutUndoneUtc = Guard.Utc(utcNow, nameof(utcNow));
    }

    public void See(DateTime utcNow) => SeenUtc ??= Guard.Utc(utcNow, nameof(utcNow));

    /// <summary>Removes who wrote, the subject and the text. What is left says only that there was a message.</summary>
    public void Erase(DateTime utcNow)
    {
        (FromName, FromAddress, Subject, References, NewText, EarlierText, Files) = (null, null, string.Empty, null, string.Empty, null, []);
        Question = null;
        ErasedUtc ??= Guard.Utc(utcNow, nameof(utcNow));
        See(utcNow);
    }

    // Longer or odd values come from outside and are never a reason to lose the message. PostgreSQL can't keep a zero character.
    private static string? Cut(string? value, int most)
    {
        var clean = value?.Replace("\0", string.Empty, StringComparison.Ordinal).Trim();
        return string.IsNullOrEmpty(clean) ? null
            : clean.Length <= most ? clean
            : clean[..(char.IsHighSurrogate(clean[most - 1]) ? most - 1 : most)];
    }
}

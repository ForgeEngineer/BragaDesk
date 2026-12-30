using BragaDesk.Domain.Common;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Domain.Entities;

/// <summary>
/// Append-only history: something that happened (a call, an email, a note…). Never edited once written;
/// a mistake is soft-deleted and logged again. Linked to at least one of company, person or deal.
/// </summary>
public sealed class Activity : SoftDeletableEntity, IAccountOwned
{
    public const int SummaryMaxLength = FieldLengths.LongText;

    private Activity()
    {
        Summary = string.Empty;
    }

    public Guid AccountId { get; private set; }

    public ActivityType Type { get; private set; }

    public ActivityDirection Direction { get; private set; }

    /// <summary>When it happened (or, for a meeting, when it is scheduled). UTC.</summary>
    public DateTime OccurredUtc { get; private set; }

    public string Summary { get; private set; }

    public Guid? CompanyId { get; private set; }

    public Guid? PersonId { get; private set; }

    public Guid? DealId { get; private set; }

    /// <summary>
    /// The user who did it, from their sign-in; for an email, the user of that mailbox. Null for import notes, and when it is
    /// not known: then nothing is shown, never a guess.
    /// </summary>
    public Guid? ByUserId { get; private set; }

    /// <summary>Written by the spreadsheet import, not by a person. The Activity screen hides these unless asked.</summary>
    public bool IsImported { get; private set; }

    /// <summary>
    /// Nobody was reached: an automatic answer, or an email that could not be delivered. It stays on the timeline, but it is no
    /// contact, no try and no reply.
    /// </summary>
    public bool IsNoContact { get; private set; }

    public void MarkAsNoContact() => IsNoContact = true;

    /// <summary>
    /// When the user said that this message of theirs needs no answer; null: nobody did. About Today only: it changes nothing of
    /// what happened, and it is no contact, no try and no answer.
    /// </summary>
    public DateTime? NoReplyNeededUtc { get; private set; }

    /// <summary>Who said so.</summary>
    public Guid? NoReplyNeededByUserId { get; private set; }

    /// <summary>"No reply needed". Said before, it stays as it was: who was first, and when.</summary>
    public void SayNoReplyNeeded(Guid byUserId, DateTime utcNow)
    {
        if (Direction != ActivityDirection.Inbound)
        {
            throw new DomainException("Only a message from them can need no reply.");
        }

        if (NoReplyNeededUtc is null)
        {
            (NoReplyNeededUtc, NoReplyNeededByUserId) = (Guard.Utc(utcNow, nameof(utcNow)), Guard.NotEmpty(byUserId, nameof(byUserId)));
        }
    }

    /// <summary>"Undo": it waits for an answer again.</summary>
    public void TakeBackNoReplyNeeded() => (NoReplyNeededUtc, NoReplyNeededByUserId) = (null, null);

    /// <summary>"Add this person", or the user said who it was: the one thing about an activity that may be added later.</summary>
    public void AttachPerson(Guid personId) => PersonId ??= Guard.NotEmpty(personId, nameof(PersonId));

    /// <summary>The background note an import adds to a new company.</summary>
    public static Activity CreateImportNote(Guid accountId, DateTime occurredUtc, string summary, Guid companyId)
    {
        var note = Create(accountId, ActivityType.Note, ActivityDirection.Internal, occurredUtc, summary, companyId);
        note.IsImported = true;
        return note;
    }

    /// <summary>
    /// Notes are always <see cref="ActivityDirection.Internal"/>; calls, emails, meetings and LinkedIn messages
    /// are Inbound or Outbound, so the follow-up rules can count attempts and replies.
    /// </summary>
    public static Activity Create(
        Guid accountId,
        ActivityType type,
        ActivityDirection direction,
        DateTime occurredUtc,
        string summary,
        Guid? companyId = null,
        Guid? personId = null,
        Guid? dealId = null,
        Guid? byUserId = null)
    {
        Guard.Defined(type, nameof(Type));
        Guard.Defined(direction, nameof(Direction));
        if ((type == ActivityType.Note) != (direction == ActivityDirection.Internal))
        {
            throw new DomainException(type == ActivityType.Note
                ? "A note is always Internal."
                : $"A {type} is Inbound or Outbound, not Internal.");
        }

        if (companyId is null && personId is null && dealId is null)
        {
            throw new DomainException("An activity needs a company, a person or a deal.");
        }

        return new Activity
        {
            AccountId = Guard.NotEmpty(accountId, nameof(AccountId)),
            Type = type,
            Direction = direction,
            OccurredUtc = Guard.Utc(occurredUtc, nameof(OccurredUtc)),
            Summary = Guard.Text(summary, nameof(Summary), SummaryMaxLength),
            CompanyId = Guard.OptionalId(companyId, nameof(CompanyId)),
            PersonId = Guard.OptionalId(personId, nameof(PersonId)),
            DealId = Guard.OptionalId(dealId, nameof(DealId)),
            ByUserId = Guard.OptionalId(byUserId, nameof(ByUserId)),
        };
    }
}

using BragaDesk.Domain.Common;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Domain.Entities;

/// <summary>
/// Keeps a company, or a person without one, off Today until a day. Remembers why they were on it
/// (<see cref="Reason"/>), so something more important brings them back early. One per user and company or person: snoozing
/// again changes it, and it hides nothing from a teammate. App state, not user content: it is not soft-deletable.
/// </summary>
public sealed class Snooze : BaseEntity, IAccountOwned
{
    private Snooze()
    {
    }

    public Guid AccountId { get; private set; }

    public Guid? CompanyId { get; private set; }

    public Guid? PersonId { get; private set; }

    /// <summary>Whose Today it is about; null (not known) counts for everybody.</summary>
    public Guid? UserId { get; private set; }

    /// <summary>The most important reason at the moment of snoozing.</summary>
    public TodayReason Reason { get; private set; }

    /// <summary>The day it is back, in the account's calendar.</summary>
    public DateOnly UntilOn { get; private set; }

    public DateTime SnoozedUtc { get; private set; }

    public static Snooze Create(
        Guid accountId, Guid? companyId, Guid? personId, TodayReason reason, DateOnly untilOn, DateTime utcNow, Guid? userId = null)
    {
        if (companyId is null == personId is null)
        {
            throw new DomainException("A snooze is for a company or for a person, not both.");
        }

        var snooze = new Snooze
        {
            AccountId = Guard.NotEmpty(accountId, nameof(AccountId)),
            CompanyId = Guard.OptionalId(companyId, nameof(CompanyId)),
            PersonId = Guard.OptionalId(personId, nameof(PersonId)),
            UserId = Guard.OptionalId(userId, nameof(UserId)),
        };
        snooze.Change(reason, untilOn, utcNow);
        return snooze;
    }

    public void Change(TodayReason reason, DateOnly untilOn, DateTime utcNow)
    {
        var snoozedUtc = Guard.Utc(utcNow, nameof(utcNow));
        Reason = Guard.Defined(reason, nameof(Reason));
        UntilOn = untilOn;
        SnoozedUtc = snoozedUtc;
    }

    /// <summary>Back on Today at once.</summary>
    public void End(DateOnly today) => UntilOn = today;
}

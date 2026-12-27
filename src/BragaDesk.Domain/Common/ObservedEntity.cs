using BragaDesk.Domain.Messages;

namespace BragaDesk.Domain.Common;

/// <summary>
/// What a company has, and a person only while they have no company: an observation (one or two sentences for {Observation} in a
/// message), and the user who is in charge of them.
/// </summary>
public abstract class ObservedEntity : SoftDeletableEntity
{
    /// <summary>The user who looks after them, or null for nobody. Never called an owner: that is a role.</summary>
    public Guid? InChargeUserId { get; private set; }

    /// <summary>Null: nobody. The caller checks that it is a user of this account.</summary>
    public void PutInCharge(Guid? userId) => InChargeUserId = Guard.OptionalId(userId, nameof(InChargeUserId));

    public string? Observation { get; private set; }

    /// <summary>When it was written, or last confirmed as still true.</summary>
    public DateTime? ObservationWrittenUtc { get; private set; }

    /// <summary>When a message with it last went out; null for a new one.</summary>
    public DateTime? ObservationUsedUtc { get; private set; }

    /// <summary>Who that message was for: "Odette"; null when it went to the company itself.</summary>
    public string? ObservationUsedWith { get; private set; }

    /// <summary>Another text is a new observation: written now, and not used yet. The same text changes nothing; blank removes it.</summary>
    public void WriteObservation(string? text, DateTime utcNow)
    {
        var clean = Guard.OptionalText(ObservationRules.Normalize(text), nameof(Observation), ObservationRules.MaxLength);
        if (clean == Observation)
        {
            return;
        }

        if (clean?.IndexOfAny(['{', '}']) >= 0)
        {
            throw new DomainException("An observation can't have braces.");
        }

        (Observation, ObservationWrittenUtc) = (clean, clean is null ? null : Guard.Utc(utcNow, nameof(ObservationWrittenUtc)));
        (ObservationUsedUtc, ObservationUsedWith) = (null, null);
    }

    /// <summary>"Still true": as if written today.</summary>
    public void RenewObservation(DateTime utcNow)
    {
        if (Observation is not null)
        {
            ObservationWrittenUtc = Guard.Utc(utcNow, nameof(ObservationWrittenUtc));
        }
    }

    /// <summary>A message with it went out.</summary>
    public void UseObservation(DateTime usedUtc, string? with)
    {
        if (Observation is not null)
        {
            ObservationUsedUtc = Guard.Utc(usedUtc, nameof(ObservationUsedUtc));
            ObservationUsedWith = Guard.OptionalText(with, nameof(ObservationUsedWith), FieldLengths.Name);
        }
    }
}

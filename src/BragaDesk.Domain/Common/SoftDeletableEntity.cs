namespace BragaDesk.Domain.Common;

/// <summary>Base for user content: never hard-deleted, only marked deleted (a global query filter hides it).</summary>
public abstract class SoftDeletableEntity : BaseEntity, ISoftDeletable
{
    public bool IsDeleted { get; private set; }

    public DateTime? DeletedUtc { get; private set; }

    /// <summary>Soft-deletes the row. Deleting twice keeps the first timestamp.</summary>
    public virtual void MarkDeleted(DateTime utcNow)
    {
        if (IsDeleted)
        {
            return;
        }

        IsDeleted = true;
        DeletedUtc = Guard.Utc(utcNow, nameof(utcNow));
    }
}

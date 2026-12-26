namespace BragaDesk.Domain.Common;

/// <summary>Marks user content that is never hard-deleted. A global query filter hides deleted rows.</summary>
public interface ISoftDeletable
{
    bool IsDeleted { get; }

    DateTime? DeletedUtc { get; }
}

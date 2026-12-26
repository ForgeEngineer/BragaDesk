namespace BragaDesk.Domain.Common;

/// <summary>
/// Base for every entity. Ids are time-ordered (UUID v7). <see cref="CreatedUtc"/> and
/// <see cref="UpdatedUtc"/> are set by the persistence layer's SaveChanges interceptor.
/// </summary>
public abstract class BaseEntity
{
    protected BaseEntity()
    {
        Id = Guid.CreateVersion7();
    }

    public Guid Id { get; private set; }

    public DateTime CreatedUtc { get; private set; }

    public DateTime UpdatedUtc { get; private set; }
}

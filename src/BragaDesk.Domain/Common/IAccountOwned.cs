namespace BragaDesk.Domain.Common;

/// <summary>Marks an entity that belongs to one Account (the tenant). A global query filter scopes it.</summary>
public interface IAccountOwned
{
    Guid AccountId { get; }
}

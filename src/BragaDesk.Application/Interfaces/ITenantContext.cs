namespace BragaDesk.Application.Interfaces;

/// <summary>
/// The caller's identity, read from the access token. The account never comes from the request body or URL.
/// Both values are null for anonymous callers or tokens without the claim; data access then returns nothing.
/// </summary>
public interface ITenantContext
{
    Guid? AccountId { get; }

    Guid? UserId { get; }
}

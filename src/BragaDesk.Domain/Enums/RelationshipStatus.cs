namespace BragaDesk.Domain.Enums;

/// <summary>Where the relationship stands. Stored and sent as an integer; values start at 1 so 0 means "missing".</summary>
public enum RelationshipStatus
{
    Lead = 1,
    Customer = 2,
    PastCustomer = 3,
    NotInterested = 4,
}

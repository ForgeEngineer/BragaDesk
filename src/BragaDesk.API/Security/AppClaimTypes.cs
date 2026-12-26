namespace BragaDesk.API.Security;

/// <summary>JWT claim names. Inbound claim mapping is off, so these are the raw names in the token.</summary>
public static class AppClaimTypes
{
    public const string UserId = "sub";
    public const string Email = "email";
    public const string AccountId = "accountId";
    public const string Role = "role";
}

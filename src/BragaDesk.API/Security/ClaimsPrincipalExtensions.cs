using System.Security.Claims;

namespace BragaDesk.API.Security;

/// <summary>The only place claims are read. Missing or malformed values come back as null.</summary>
public static class ClaimsPrincipalExtensions
{
    public static Guid? GetUserId(this ClaimsPrincipal principal) =>
        ReadGuid(principal, AppClaimTypes.UserId);

    public static Guid? GetAccountId(this ClaimsPrincipal principal) =>
        ReadGuid(principal, AppClaimTypes.AccountId);

    private static Guid? ReadGuid(ClaimsPrincipal principal, string claimType)
    {
        if (principal.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        return Guid.TryParse(principal.FindFirst(claimType)?.Value, out var value) && value != Guid.Empty
            ? value
            : null;
    }
}

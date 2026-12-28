using BragaDesk.Application.Interfaces;
using Microsoft.AspNetCore.Authentication.JwtBearer;

namespace BragaDesk.API.Security;

/// <summary>
/// A token says who somebody was when it was made. Every request asks the database whether they are still on the team, so
/// whoever is removed is out on their next request (401) and not when the token runs out.
/// </summary>
public static class ActiveUserCheck
{
    public static async Task OnTokenValidated(TokenValidatedContext context)
    {
        var account = context.Principal!.GetAccountId();

        // Finished also when the page was closed meanwhile: it takes a moment, and cut off it would be an error in the log.
        var user = context.Principal!.GetUserId() is { } id
            ? await context.HttpContext.RequestServices.GetRequiredService<IUserAccess>().FindAsync(id, CancellationToken.None)
            : null;
        if (user is null || (account is not null && account != user.AccountId))
        {
            context.Fail("The user is not active in this account.");
        }
    }
}

using BragaDesk.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace BragaDesk.API.Hosting;

/// <summary>
/// While the tables are older than the app, nothing of the API is tried: half of it would fail in the middle, and nobody could
/// sign in to be told why. So everybody gets the same clear answer, with what a manager has to do.
/// </summary>
public sealed class TablesGate(RequestDelegate next, IDatabaseTables tables)
{
    public const string Code = "database_outdated";

    public const string Message =
        "The app was updated, but its database was not yet. Nothing is lost. Please try again in a few minutes. "
        + "If you manage this app: run the file made by tools/migration-script.ps1 in the database. docs/DEPLOY.md explains how.";

    public async Task InvokeAsync(HttpContext context, IProblemDetailsService problems)
    {
        if (!context.Request.Path.StartsWithSegments("/api") || !await tables.AreOldAsync(context.RequestAborted))
        {
            await next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await problems.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = "The database has to be updated",
                Detail = Message,
                Extensions = { ["code"] = Code },
            },
        });
    }
}

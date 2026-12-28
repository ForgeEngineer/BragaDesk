using BragaDesk.Application.Features.Demo;
using BragaDesk.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace BragaDesk.API.Hosting;

/// <summary>
/// While the tables are older than the app, nothing of the API is tried: half of it would fail in the middle, and nobody could
/// sign in to be told why. So everybody gets the same clear answer, with what a manager has to do. The same for a database that
/// is not the one this app may work with, or whose update failed; and the demo does nothing before it could look.
/// </summary>
public sealed class TablesGate(RequestDelegate next, IDatabaseTables tables, DemoMode demo)
{
    public const string Code = "database_outdated";

    public const string Message =
        "The app was updated, and its database is not ready yet. Nothing is lost. Please try again in a few minutes. "
        + "If you manage this app and it stays like this: docs/DEPLOY.md explains what to do.";

    public const string WrongKindCode = "database_wrong_kind";

    public const string WrongKindMessage =
        "The app is connected to a database that is not the right one for it, so it does nothing. If you manage this app: the file logs/start-problem.txt or the log says why.";

    public const string FailedCode = "database_update_failed";

    public const string FailedMessage =
        "The app was updated, but its database could not be. Nothing is lost, and nothing was changed. If you manage this app: the file logs/start-problem.txt or the log says why.";

    public const string NoAnswerCode = "database_no_answer";

    public async Task InvokeAsync(HttpContext context, IProblemDetailsService problems)
    {
        var state = context.Request.Path.StartsWithSegments("/api") ? await tables.GetStateAsync(context.RequestAborted) : DatabaseState.Fits;
        if (state == DatabaseState.Fits || (state == DatabaseState.NoAnswer && !demo.IsOn))
        {
            await next(context);
            return;
        }

        var (code, title, message) = state switch
        {
            DatabaseState.Old => (Code, "The database has to be updated", Message),
            DatabaseState.WrongKind => (WrongKindCode, "The wrong database", WrongKindMessage),
            DatabaseState.Failed => (FailedCode, "The database could not be updated", FailedMessage),
            _ => (NoAnswerCode, "The database gives no answer", "The database gives no answer. Please try again in a minute."),
        };

        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await problems.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status503ServiceUnavailable,
                Title = title,
                Detail = message,
                Extensions = { ["code"] = code },
            },
        });
    }
}

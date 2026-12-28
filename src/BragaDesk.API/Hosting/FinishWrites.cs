namespace BragaDesk.API.Hosting;

/// <summary>
/// Whoever presses a button and at once closes or reloads the page has still pressed it, and the screen already showed it as
/// done. So a write that arrived is finished, also when nobody waits for its answer any more. Reading may stop.
/// </summary>
public sealed class FinishWrites(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context)
    {
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
        {
            context.RequestAborted = CancellationToken.None;
        }

        return next(context);
    }
}

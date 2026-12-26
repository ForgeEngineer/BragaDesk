using BragaDesk.Application.Common.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace BragaDesk.API.Middleware;

/// <summary>
/// Last line of defence for bugs and infrastructure failures: logs what and where (never the
/// message, which can hold what the user typed), returns a generic
/// ProblemDetails (code <c>server_error</c>). Never a stack trace or exception message.
/// </summary>
public sealed class GlobalExceptionHandler(
    IProblemDetailsService problemDetails,
    ILogger<GlobalExceptionHandler> logger) : IExceptionHandler
{
    public const string ServerErrorCode = "server_error";

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            // The client went away; nothing useful to send.
            logger.LogInformation("Request {Path} was cancelled by the client.", httpContext.Request.Path);
            httpContext.Response.StatusCode = 499;
            return true;
        }

        logger.LogError(
            "Unhandled exception for {Method} {Path}: {Exception}",
            httpContext.Request.Method, httpContext.Request.Path, SafeException.Describe(exception));

        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status500InternalServerError,
                Title = "Something went wrong.",
                Detail = "An unexpected error occurred. Please try again.",
                Extensions = { ["code"] = ServerErrorCode },
            },
        });
    }
}

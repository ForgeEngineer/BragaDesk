using BragaDesk.API.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace BragaDesk.API.Security;

/// <summary>
/// CSRF defence for the cookie-authenticated endpoints (refresh, logout). The request must carry
/// <c>X-BD-CSRF: 1</c> (a custom header forces a CORS preflight, which only the configured client passes) and an
/// <c>Origin</c> equal to the configured client origin. Otherwise 403 with code <c>auth.csrf_failed</c>.
/// </summary>
public sealed class RequireCsrfHeaderAttribute() : TypeFilterAttribute(typeof(CsrfFilter))
{
    public const string HeaderName = "X-BD-CSRF";
    public const string HeaderValue = "1";
    public const string ErrorCode = "auth.csrf_failed";

    private sealed class CsrfFilter(IOptions<ClientOptions> client, ILogger<CsrfFilter> logger) : IActionFilter
    {
        public void OnActionExecuting(ActionExecutingContext context)
        {
            var request = context.HttpContext.Request;
            var headerOk = request.Headers[HeaderName] == HeaderValue;
            var originOk = client.Value.IsClientOrigin(request.Headers.Origin);
            if (headerOk && originOk)
            {
                return;
            }

            logger.LogWarning(
                "CSRF check failed for {Path} (header present: {HeaderOk}, origin allowed: {OriginOk}).",
                request.Path, headerOk, originOk);

            var problem = new ProblemDetails
            {
                Status = StatusCodes.Status403Forbidden,
                Title = "Forbidden",
                Detail = "This request was refused for security reasons. Please reload the app and try again.",
                Extensions = { ["code"] = ErrorCode, ["traceId"] = context.HttpContext.TraceIdentifier },
            };
            context.Result = new ObjectResult(problem)
            {
                StatusCode = StatusCodes.Status403Forbidden,
                ContentTypes = { "application/problem+json" },
            };
        }

        public void OnActionExecuted(ActionExecutedContext context)
        {
        }
    }
}

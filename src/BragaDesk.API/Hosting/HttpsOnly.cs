using BragaDesk.API.Options;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace BragaDesk.API.Hosting;

/// <summary>
/// On a server: pages asked for without encryption go to the https address, and nothing else is answered. The address comes from
/// the settings, never from the request. A proxy that says the visitor came with https is not sent there again, wherever the
/// request came from: that would be a loop, and whoever lies about it only skips their own redirect.
/// </summary>
public sealed class HttpsOnly(RequestDelegate next, IOptions<ClientOptions> client)
{
    public const string Code = "https_required";

    public async Task InvokeAsync(HttpContext context, IProblemDetailsService problems)
    {
        var request = context.Request;
        if (request.IsHttps || string.Equals(request.Headers[VisitorAddress.SchemeHeader], Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method))
        {
            // Not a permanent one: a browser would remember a mistake in the settings for ever.
            context.Response.Redirect($"{client.Value.Origin.TrimEnd('/')}{request.PathBase.ToUriComponent()}{request.Path.ToUriComponent()}{request.QueryString.ToUriComponent()}", permanent: false, preserveMethod: true);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await problems.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "Bad Request",
                Detail = "This works only over https.",
                Extensions = { ["code"] = Code },
            },
        });
    }
}

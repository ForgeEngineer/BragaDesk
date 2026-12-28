using BragaDesk.Application.Features.Demo;

namespace BragaDesk.API.Hosting;

/// <summary>
/// What every answer says besides its content: how a browser must treat it, and that nobody keeps an answer of the API. Set
/// when the answer starts, so an error page or a handler can't leave it out.
/// </summary>
public sealed class ResponseHeaders(RequestDelegate next, PwaFiles pwa, DemoMode demo)
{
    public const string NothingPolicy = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";

    public Task InvokeAsync(HttpContext context)
    {
        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers.XContentTypeOptions = "nosniff";
            headers.XFrameOptions = "DENY";
            headers["Referrer-Policy"] = "same-origin";
            headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=(), payment=(), usb=(), browsing-topics=()";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers.ContentSecurityPolicy = IsPage(context) ? pwa.PagePolicy : NothingPolicy;

            // Search engines may show the first page of the demo, and nothing else of it.
            if (demo.IsOn && context.Request.Path.Value is not ("/" or ""))
            {
                headers["X-Robots-Tag"] = "noindex, nofollow";
            }

            // Files of the app say themselves how long they are good for (PwaFiles). Everything else is never kept, by anybody.
            if (!context.Items.ContainsKey(PwaFiles.ServedKey))
            {
                headers.CacheControl = "no-store";
                headers.Remove("Expires");
                headers.Remove("Pragma");
            }

            return Task.CompletedTask;
        });
        return next(context);
    }

    // A worker script brings its own policy, and works under it: it needs the one of the pages.
    private static bool IsPage(HttpContext context) => context.Items.ContainsKey(PwaFiles.ServedKey);
}

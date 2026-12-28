using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using BragaDesk.Application.Common.Results;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.FileProviders;
using Microsoft.Net.Http.Headers;

namespace BragaDesk.API.Hosting;

/// <summary>
/// The built PWA, when it lies in wwwroot (a published app): its files, its pages, and what a browser may run on them. Without
/// it, as in development, the API only answers as an API.
/// </summary>
public sealed partial class PwaFiles
{
    public const string ServedKey = "bd-pwa-file";

    /// <summary>Asked for again each time, and not to be changed on the way: the service worker compares the page with its fingerprint.</summary>
    public const string CheckAgain = "no-cache, no-transform";

    /// <summary>The name changes when the content does.</summary>
    public const string KeepLong = "public, max-age=31536000, immutable";

    private const string Index = "index.html";
    private readonly IFileProvider _files;

    public PwaFiles(IWebHostEnvironment environment)
    {
        _files = environment.WebRootFileProvider;
        var index = _files.GetFileInfo(Index);
        IsThere = index.Exists;
        PagePolicy = BuildPolicy(IsThere ? Read(index) : string.Empty);
    }

    public bool IsThere { get; }

    /// <summary>
    /// Scripts: the app's own files and the one small script inside index.html, by its fingerprint. Styles may be inline, because
    /// Angular puts the styles of its components into the page while it runs, and its page can't have a new secret each time (the
    /// service worker keeps it).
    /// </summary>
    public string PagePolicy { get; }

    /// <summary>For every file of wwwroot.</summary>
    public static void Describe(HttpContext context, string name)
    {
        context.Items[ServedKey] = true;
        context.Response.Headers.CacheControl = HasFingerprint().IsMatch(name) ? KeepLong : CheckAgain;
    }

    /// <summary>
    /// For whatever no endpoint answers: under /api a 404 in JSON; an address of a page gets the app, which shows that page; a
    /// file that isn't there is a 404.
    /// </summary>
    public async Task AnswerAsync(HttpContext context, Func<Task> next)
    {
        var request = context.Request;
        if (context.GetEndpoint() is not null)
        {
            await next();
            return;
        }

        if (request.Path.StartsWithSegments("/api"))
        {
            await NotFoundAsync(context);
            return;
        }

        if (!IsThere)
        {
            await next();
            return;
        }

        if ((HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)) && !Path.HasExtension(request.Path.Value))
        {
            var index = _files.GetFileInfo(Index);
            Describe(context, Index);
            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.ContentLength = index.Length;
            if (HttpMethods.IsGet(request.Method))
            {
                await context.Response.SendFileAsync(index, context.RequestAborted);
            }

            return;
        }

        await NotFoundAsync(context);
    }

    private static async Task NotFoundAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        await context.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = StatusCodes.Status404NotFound,
                Title = "Not Found",
                Detail = "There is nothing at this address.",
                Extensions = { ["code"] = ErrorCodes.NotFound },
            },
        });
    }

    public static string BuildPolicy(string index)
    {
        // A browser reads every line break as \n, and takes the fingerprint of that.
        var text = index.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        var inline = InlineScript().Matches(text)
            .Select(m => $" 'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(m.Groups[1].Value)))}'");
        return "default-src 'none'; "
            + $"script-src 'self'{string.Concat(inline)}; "
            + "style-src 'self' 'unsafe-inline'; img-src 'self'; font-src 'self'; connect-src 'self'; manifest-src 'self'; worker-src 'self'; "
            + "base-uri 'self'; form-action 'self'; frame-ancestors 'none'";
    }

    private static string Read(IFileInfo file)
    {
        using var reader = new StreamReader(file.CreateReadStream(), Encoding.UTF8);
        return reader.ReadToEnd();
    }

    // main-BT4Y3LIW.js, media/plus-jakarta-sans-latin-wght-normal-PC6KP6XZ.woff2: only the build makes files of these kinds.
    [GeneratedRegex(@"-[A-Za-z0-9_\-]{8}\.(js|css|woff2)$")]
    private static partial Regex HasFingerprint();

    // A script with a src is a file of ours; one of type JSON doesn't run.
    [GeneratedRegex(@"<script(?![^>]*\ssrc=)[^>]*>(.*?)</script>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex InlineScript();
}

using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using BragaDesk.API.Options;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Demo;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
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
    private const string HtmlType = "text/html; charset=utf-8";
    private const string WorkerList = "ngsw.json";
    private readonly IFileProvider _files;

    /// <summary>In the demo only: the page with what a shared link needs, and the list of the service worker that fits it.</summary>
    private readonly Dictionary<string, (string Type, byte[] Bytes)> _demo = new(StringComparer.OrdinalIgnoreCase);

    public PwaFiles(IWebHostEnvironment environment, DemoMode demo, IOptions<ClientOptions> client)
    {
        _files = environment.WebRootFileProvider;
        var index = _files.GetFileInfo(Index);
        IsThere = index.Exists;
        PagePolicy = BuildPolicy(IsThere ? Read(index) : string.Empty);
        if (demo.IsOn && IsThere)
        {
            var page = Encoding.UTF8.GetBytes(DemoPage.AddTo(Read(index), client.Value.Origin));
            _demo["/" + Index] = (HtmlType, page);
            if (_files.GetFileInfo(WorkerList) is { Exists: true } list)
            {
                _demo["/" + WorkerList] = ("application/json", Encoding.UTF8.GetBytes(DemoPage.CorrectList(Read(list), page)));
            }
        }
    }

    /// <summary>In the demo, the two files that are not sent as they lie in the folder. Goes before the other files.</summary>
    public Task AnswerDemoFileAsync(HttpContext context, Func<Task> next) =>
        IsRead(context.Request) && _demo.TryGetValue(context.Request.Path.Value ?? string.Empty, out var file) ? SendAsync(context, file) : next();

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

        if (IsRead(request) && !Path.HasExtension(request.Path.Value))
        {
            if (_demo.TryGetValue("/" + Index, out var page))
            {
                await SendAsync(context, page);
                return;
            }

            var index = _files.GetFileInfo(Index);
            Describe(context, Index);
            context.Response.ContentType = HtmlType;
            context.Response.ContentLength = index.Length;
            if (HttpMethods.IsGet(request.Method))
            {
                await context.Response.SendFileAsync(index, context.RequestAborted);
            }

            return;
        }

        await NotFoundAsync(context);
    }

    private static bool IsRead(HttpRequest request) => HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method);

    private static async Task SendAsync(HttpContext context, (string Type, byte[] Bytes) file)
    {
        Describe(context, Index);
        context.Response.ContentType = file.Type;
        context.Response.ContentLength = file.Bytes.Length;
        if (HttpMethods.IsGet(context.Request.Method))
        {
            await context.Response.Body.WriteAsync(file.Bytes, context.RequestAborted);
        }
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

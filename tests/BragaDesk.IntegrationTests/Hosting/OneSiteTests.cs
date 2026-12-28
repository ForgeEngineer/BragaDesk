using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BragaDesk.IntegrationTests.Auth;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Hosting;

/// <summary>One address for the app and its API: pages, what may be kept, https only, and what every answer says to the browser.</summary>
public sealed partial class OneSiteTests
{
    [Theory]
    [InlineData("/")]
    [InlineData("/companies")]
    [InlineData("/companies/0199a5b2-0000-7000-8000-000000000001?tab=1")]
    [InlineData("/apiary")]
    public async Task An_address_of_a_page_gets_the_app(string path)
    {
        using var server = new Server();

        var answer = await server.Https().GetAsync(path);

        Assert.Equal((HttpStatusCode.OK, "text/html"), (answer.StatusCode, answer.Content.Headers.ContentType?.MediaType));
        Assert.Contains("<app-root>", await answer.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await server.Https().SendAsync(new HttpRequestMessage(HttpMethod.Head, path))).StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api")]
    [InlineData("GET", "/api/v1/nothing-here")]
    [InlineData("POST", "/api/v1/nothing/here")]
    [InlineData("GET", "/API/v1/nothing-here")]
    [InlineData("GET", "/main-OLDOLD12.js")] // of a version before
    [InlineData("GET", "/help/none.png")]
    [InlineData("POST", "/companies")]
    public async Task What_is_not_there_is_a_404_in_json_and_never_the_page(string method, string path)
    {
        using var server = new Server();

        var answer = await server.Https().SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        await ProblemAsync(answer, HttpStatusCode.NotFound, "not_found");
        Assert.Equal("no-store", answer.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Without_the_app_in_wwwroot_it_answers_as_before()
    {
        using var factory = new BragaDeskApiFactory();
        var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/companies")).StatusCode);
        await ProblemAsync(await client.GetAsync("/api/v1/nothing-here"), HttpStatusCode.NotFound, "not_found");
    }

    [Fact]
    public async Task Files_with_a_fingerprint_are_kept_and_everything_else_is_checked_again()
    {
        using var server = new Server();
        var client = server.Https();

        foreach (var path in new[] { "/" + Server.Script, "/styles-ABCD1234.css", "/media/font-normal-ABCD1234.woff2" })
        {
            Assert.Equal("public,max-age=31536000,immutable", await KeptAsync(path));
        }

        foreach (var path in new[] { "/", "/index.html", "/companies", "/ngsw-worker.js", "/ngsw.json", "/manifest.webmanifest", "/help/one.png" })
        {
            Assert.Equal("no-cache,no-transform", await KeptAsync(path));
        }

        async Task<string> KeptAsync(string path)
        {
            var answer = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            return Assert.Single(answer.Headers.NonValidated["Cache-Control"]).Replace(" ", string.Empty, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task No_answer_of_the_api_is_ever_kept()
    {
        using var server = new Server(("RateLimiting:CredentialsPermitLimit", "3"));
        var client = server.Https();
        var registered = await AuthHttp.RegisterAsync(client, AuthHttp.NewEmail());
        var token = await AuthHttp.AccessTokenAsync(registered);

        var answers = new List<HttpResponseMessage> { registered, await client.GetAsync("/health"), await client.GetAsync("/api/v1/companies") };
        Assert.Equal(HttpStatusCode.Unauthorized, answers[^1].StatusCode);
        for (var i = 0; i < 3; i++)
        {
            answers.Add(await AuthHttp.LoginAsync(client, "nobody@x.example"));
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, answers[^1].StatusCode);
        client.WithBearer(token);
        answers.Add(await client.GetAsync("/api/v1/companies"));
        answers.Add(await client.GetAsync("/api/v1/auth/registration"));
        answers.Add(await client.GetAsync($"/api/v1/companies/{Guid.NewGuid()}"));
        answers.Add(await client.PostAsJsonAsync("/api/v1/companies", new { }));

        Assert.All(answers, a => Assert.Equal("no-store", a.Headers.CacheControl?.ToString()));
    }

    [Fact]
    public async Task Only_https_and_no_loop_behind_a_proxy()
    {
        using var server = new Server(("Proxy:Networks", "192.0.2.0/24"));
        var plain = server.Http();

        var sent = await plain.GetAsync("/companies?view=customers");
        Assert.Equal(HttpStatusCode.TemporaryRedirect, sent.StatusCode);
        Assert.Equal(BragaDeskApiFactory.ClientOrigin + "/companies?view=customers", sent.Headers.Location?.OriginalString); // of the settings, never of the request
        Assert.Equal("no-store", sent.Headers.CacheControl?.ToString());
        await ProblemAsync(await AuthHttp.LoginAsync(plain, "nobody@x.example"), HttpStatusCode.BadRequest, "https_required");

        // The proxy came with https to the visitor and without to us: answered, not sent away again.
        var through = await SendAsync(plain, "192.0.2.4", "https");
        Assert.Equal(HttpStatusCode.OK, through.StatusCode);
        Assert.Equal("max-age=31536000", Assert.Single(through.Headers.GetValues("Strict-Transport-Security")));

        // The other way round: the visitor has no https, so they are sent there.
        Assert.Equal(HttpStatusCode.TemporaryRedirect, (await SendAsync(server.Https(), "192.0.2.4", "http")).StatusCode);

        // A proxy nobody configured: still no loop.
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(plain, "203.0.113.9", "https")).StatusCode);

        static Task<HttpResponseMessage> SendAsync(HttpClient client, string sender, string scheme)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, "/");
            request.Headers.Add(BragaDeskApiFactory.SenderHeader, sender);
            request.Headers.Add("X-Forwarded-Proto", scheme);
            return client.SendAsync(request);
        }
    }

    [Fact]
    public async Task The_session_cookie_is_for_https_and_this_site_only()
    {
        using var server = new Server();

        var cookie = AuthHttp.RefreshSetCookie(await AuthHttp.RegisterAsync(server.Https(), AuthHttp.NewEmail()))!;

        Assert.True(cookie.Secure && cookie.HttpOnly);
        Assert.Equal((Microsoft.Net.Http.Headers.SameSiteMode.Strict, "/api/v1/auth"), (cookie.SameSite, cookie.Path.ToString()));
    }

    [Fact]
    public async Task Every_answer_tells_the_browser_what_it_may_do()
    {
        using var server = new Server();
        var client = server.Https();

        foreach (var path in new[] { "/", "/companies", "/" + Server.Script, "/ngsw-worker.js", "/api/v1/companies", "/api/v1/nothing", "/health", "/none.js" })
        {
            var headers = (await client.GetAsync(path)).Headers;
            Assert.Equal(["nosniff"], headers.GetValues("X-Content-Type-Options"));
            Assert.Equal(["DENY"], headers.GetValues("X-Frame-Options"));
            Assert.Equal(["same-origin"], headers.GetValues("Referrer-Policy"));
            Assert.Equal(["same-origin"], headers.GetValues("Cross-Origin-Opener-Policy"));
            Assert.Contains("camera=()", Assert.Single(headers.GetValues("Permissions-Policy")));
            Assert.Equal(["max-age=31536000"], headers.GetValues("Strict-Transport-Security"));
            var policy = Assert.Single(headers.GetValues("Content-Security-Policy"));
            Assert.StartsWith("default-src 'none'; ", policy);
            Assert.Contains("frame-ancestors 'none'", policy);
            Assert.False(headers.Contains("Server") || headers.Contains("X-Powered-By"));
        }
    }

    [Fact]
    public async Task The_page_may_run_its_own_scripts_and_the_one_inside_it_and_nothing_else()
    {
        using var server = new Server();
        var answer = await server.Https().GetAsync("/today");
        var policy = Assert.Single(answer.Headers.GetValues("Content-Security-Policy")).Split("; ").ToDictionary(p => p.Split(' ')[0], p => p[(p.IndexOf(' ', StringComparison.Ordinal) + 1)..]);

        var inline = Assert.Single(InlineScript().Matches((await answer.Content.ReadAsStringAsync()).Replace("\r\n", "\n", StringComparison.Ordinal))).Groups[1].Value;
        Assert.Equal($"'self' 'sha256-{Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(inline)))}'", policy["script-src"]);
        Assert.Equal("'self'", policy["connect-src"]);
        Assert.DoesNotContain("unsafe-eval", string.Concat(policy.Values));
        Assert.DoesNotContain("*", string.Concat(policy.Values));
        Assert.DoesNotContain("http", string.Concat(policy.Values));
    }

    [Fact]
    public async Task The_log_and_the_settings_can_not_be_downloaded()
    {
        using var server = new Server();
        var client = server.Https();
        await client.GetAsync("/");
        File.WriteAllText(Path.Combine(server.Folder, "web.config"), "secret");

        foreach (var path in new[] { "/web.config", "/logs/readme.txt", "/../web.config", "/%2e%2e/web.config", "/..%5cweb.config" })
        {
            Assert.DoesNotContain("secret", await client.GetStringAsync(path).ContinueWith(t => t.IsFaulted ? string.Empty : t.Result));
        }
    }

    [GeneratedRegex("<script>(.*?)</script>", RegexOptions.Singleline)]
    private static partial Regex InlineScript();
}

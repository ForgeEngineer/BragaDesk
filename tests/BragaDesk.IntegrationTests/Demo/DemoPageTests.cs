using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using BragaDesk.API.Hosting;
using BragaDesk.IntegrationTests.Hosting;

namespace BragaDesk.IntegrationTests.Demo;

/// <summary>What the server sends before any script runs: that is all the preview of a shared link and a search engine see.</summary>
public sealed partial class DemoPageTests
{
    [GeneratedRegex("<meta (?:name|property)=\"(?<name>[^\"]+)\" content=\"(?<value>[^\"]*)\">")]
    private static partial Regex Meta();

    [Fact]
    public async Task A_shared_link_has_a_title_a_text_and_a_picture_with_complete_addresses()
    {
        using var lab = new DemoLab();
        using var server = Start(lab, isDemo: true);
        var page = await server.Https().GetStringAsync("/");
        var tags = Meta().Matches(page).ToDictionary(m => m.Groups["name"].Value, m => WebUtility.HtmlDecode(m.Groups["value"].Value));
        var site = BragaDeskApiFactory.ClientOrigin;
        Assert.Contains($"<title>{WebUtility.HtmlEncode(DemoPage.Title)}</title>", page);
        Assert.Equal(DemoPage.Title, tags["og:title"]);
        Assert.Equal(DemoPage.Description, tags["og:description"]);
        Assert.Equal(DemoPage.Description, tags["description"]);
        Assert.Equal(site + "/", tags["og:url"]);
        Assert.Equal(site + "/demo/share.png", tags["og:image"]);
        Assert.Equal(("1200", "627"), (tags["og:image:width"], tags["og:image:height"]));
        Assert.Equal("summary_large_image", tags["twitter:card"]);
        Assert.Contains($"<link rel=\"canonical\" href=\"{site}/\">", page);
        Assert.Equal(24, JsonDocument.Parse(tags["bd-demo"]).RootElement.GetProperty("lookAroundHours").GetInt32());
        Assert.True(page.IndexOf("og:image", StringComparison.Ordinal) < page.IndexOf("</head>", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Search_engines_may_show_the_first_page_and_nothing_else()
    {
        using var lab = new DemoLab();
        using var server = Start(lab, isDemo: true);
        var client = server.Https();
        Assert.False((await client.GetAsync("/")).Headers.Contains("X-Robots-Tag"));
        foreach (var url in new[] { "/companies", "/sign-in", "/about-demo", "/index.html", "/ngsw.json", $"/{Server.Script}", "/api/v1/auth/registration", "/api/v1/nothing", "/nothing.png" })
        {
            Assert.Equal(["noindex, nofollow"], (await client.GetAsync(url)).Headers.GetValues("X-Robots-Tag"));
        }
    }

    [Fact]
    public async Task The_service_worker_gets_the_fingerprint_of_the_page_that_is_sent()
    {
        using var lab = new DemoLab();
        using var server = Start(lab, isDemo: true);
        File.WriteAllText(Path.Combine(server.Site, "ngsw.json"), """{"configVersion":1,"hashTable":{"/index.html":"old","/main.js":"same"}}""");
        var client = server.Https();
        var page = await client.GetByteArrayAsync("/index.html");
        Assert.Equal(page, await client.GetByteArrayAsync("/companies"));
        var answer = await client.GetAsync("/ngsw.json");
        Assert.Equal("application/json", answer.Content.Headers.ContentType!.MediaType);
        Assert.True(answer.Headers.CacheControl is { NoCache: true, NoTransform: true });
        var hashes = JsonDocument.Parse(await answer.Content.ReadAsStringAsync()).RootElement.GetProperty("hashTable");
        Assert.Equal(Convert.ToHexStringLower(SHA1.HashData(page)), hashes.GetProperty("/index.html").GetString());
        Assert.Equal("same", hashes.GetProperty("/main.js").GetString());
    }

    [Fact]
    public async Task Without_the_demo_the_files_are_sent_as_they_are()
    {
        using var lab = new DemoLab();
        using var server = Start(lab, isDemo: false);
        var client = server.Https();
        foreach (var url in new[] { "/", "/index.html" })
        {
            var answer = await client.GetAsync(url);
            Assert.False(answer.Headers.Contains("X-Robots-Tag"));
            Assert.Equal(File.ReadAllBytes(Path.Combine(server.Site, "index.html")), await answer.Content.ReadAsByteArrayAsync());
        }

        Assert.Equal("{}", await client.GetStringAsync("/ngsw.json"));
    }

    [Fact]
    public void The_demo_starts_on_a_server_without_a_folder_for_mailbox_keys_and_says_in_the_log_that_it_is_the_demo()
    {
        using var lab = new DemoLab();
        using var server = Start(lab, isDemo: true);
        server.Factory.Settings["DataProtection:KeysPath"] = string.Empty;
        server.Https();
        Assert.Contains("This is the public demo", server.Log());
    }

    [Theory]
    [InlineData("Demo:Enabled", "yes", "must be true or false")]
    [InlineData("Demo:MaxAccounts", "0", "must be a whole number above 0")]
    [InlineData("Demo:LookAroundPerHour", "many", "must be a whole number above 0")]
    [InlineData("Demo:RegisterPerHour", "-1", "must be a whole number above 0")]
    public void A_wrong_setting_of_the_demo_is_said_by_name(string key, string value, string problem)
    {
        using var server = new Server((key, value));
        Assert.Contains($"{key} {problem}", Assert.Throws<InvalidOperationException>(() => server.Https()).Message);
    }

    [Fact]
    public void The_wrong_database_is_said_in_the_file_for_whoever_installs_it()
    {
        using var lab = new DemoLab();
        using (var demo = Start(lab, isDemo: true))
        {
            demo.Https();
        }

        using var normal = Start(lab, isDemo: false);
        Assert.Throws<InvalidOperationException>(() => normal.Https());
        Assert.Contains("This database belongs to the public demo", normal.StartProblem());
    }

    private static Server Start(DemoLab lab, bool isDemo)
    {
        var server = new Server();
        server.Factory.Database = lab.Database;
        server.Factory.IsDemo = isDemo;
        return server;
    }
}

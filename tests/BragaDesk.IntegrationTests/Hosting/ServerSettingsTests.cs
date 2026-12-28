using System.Net;

namespace BragaDesk.IntegrationTests.Hosting;

/// <summary>On a server a missing, weak or forgotten setting stops the start, with its name in a file and its value nowhere.</summary>
public sealed class ServerSettingsTests
{
    public static TheoryData<string, string, string> Wrong => new()
    {
        { "Jwt:SigningKey", "", "Jwt:SigningKey is missing" },
        { "Jwt:SigningKey", "Zq7-short-secret", "Jwt:SigningKey must be at least" },
        { "Jwt:SigningKey", "Zq7Zq7Zq7Zq7Zq7Zq7Zq7Zq7Zq7Zq7Zq7Zq7Zq7Zq7Zq7Zq7", "Jwt:SigningKey is too easy to guess" },
        { "Jwt:SigningKey", "Zq7-CHANGE_ME-aaaaaaaabbbbbbbbccccccccdddddddd", "Jwt:SigningKey is missing or a placeholder" },
        { "Jwt:Issuer", "", "Jwt:Issuer is missing" },
        { "Client:Origin", "", "Client:Origin is missing" },
        { "Client:Origin", "http://zq7.example", "Client:Origin must be the address people open, with https://" },
        { "Client:Origin", "https://zq7.example/app", "Client:Origin must be the address people open" },
        { "DataProtection:KeysPath", "", "DataProtection:KeysPath is missing" },
        { "DataProtection:KeysPath", "zq7-relative", "DataProtection:KeysPath must be a full path" },
        { "Proxy:Networks", "zq7.example", "Proxy:Networks must be address ranges" },
        { "Proxy:Networks", "0.0.0.0/0", "Proxy:Networks must be address ranges" }, // everybody would be the proxy
        { "Database:MaxConnections", "zq7", "Database:MaxConnections must be a whole number" },
        { "Database:MaxConnections", "0", "Database:MaxConnections must be a whole number" },
        { "Auth:AllowRegistration", "zq7", "Auth:AllowRegistration must be true or false" },
        { "Database:UpdateAtStart", "zq7", "Database:UpdateAtStart must be true or false" },
        { "Anthropic:ApiKey", "CHANGE_ME_zq7", "Anthropic:ApiKey is missing or a placeholder" }, // not required, but not finished either
        { "ConnectionStrings:DefaultConnection", "", "ConnectionStrings:DefaultConnection is missing" },
        { "ConnectionStrings:DefaultConnection", "Host=zq7;Database=zq7;Username=zq7", "ConnectionStrings:DefaultConnection has no password" },
        { "ConnectionStrings:DefaultConnection", "zq7 zq7=zq7", "ConnectionStrings:DefaultConnection can't be read" },
    };

    [Theory]
    [MemberData(nameof(Wrong))]
    public void It_does_not_start_and_says_which_setting(string key, string value, string says)
    {
        using var server = new Server((key, value));

        var problem = Assert.Throws<InvalidOperationException>(() => server.Https());

        var file = server.StartProblem();
        Assert.StartsWith("Refusing to start.", problem.Message);
        Assert.Contains(says, problem.Message);
        Assert.Contains(says, file);
        Assert.Contains("Jwt__SigningKey", file); // how the name is written in web.config
        Assert.DoesNotContain("zq7", problem.Message + file, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void The_keys_must_not_be_where_everybody_can_download_them()
    {
        using var server = new Server();
        server.Factory.Settings["DataProtection:KeysPath"] = Path.Combine(server.Site, "keys");

        Assert.Contains("must not be inside wwwroot", Assert.Throws<InvalidOperationException>(() => server.Https()).Message);
    }

    [Fact]
    public async Task It_names_everything_at_once_and_forgets_the_problem_after_a_good_start()
    {
        using var server = new Server(("Jwt:Issuer", ""), ("Client:Origin", "CHANGE_ME"));
        Assert.Throws<InvalidOperationException>(() => server.Https());
        var file = server.StartProblem();
        Assert.Contains("Jwt:Issuer", file);
        Assert.Contains("Client:Origin", file);

        using var fixedNow = new Server(("Logs:Folder", server.Logs));
        Assert.Equal(HttpStatusCode.OK, (await fixedNow.Https().GetAsync("/health")).StatusCode);
        Assert.False(File.Exists(Path.Combine(server.Logs, "start-problem.txt")));
        Assert.Contains("BragaDesk", server.Log());
    }

    [Fact]
    public async Task A_database_that_does_not_answer_is_no_reason_not_to_start()
    {
        using var server = new Server(("ConnectionStrings:DefaultConnection", "Host=127.0.0.1;Port=1;Database=bd_test_none;Username=nobody;Password=" + "zq7;Timeout=2"));

        Assert.Equal(HttpStatusCode.OK, (await server.Https().GetAsync("/")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await server.Https().GetAsync("/health")).StatusCode);
        Assert.DoesNotContain("zq7", server.Log());
    }
}

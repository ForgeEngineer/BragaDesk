using System.Text.Json;
using System.Xml.Linq;

namespace BragaDesk.IntegrationTests.Hosting;

/// <summary>The checks and the web.config of tools/publish.ps1 on made-up folders. The real thing is published by tools/e2e.ps1 -Published.</summary>
public sealed class PublishCheckTests : IDisposable
{
    private const string Secret = "Zq7pass";
    private const string Load = ". .\\tools\\lib\\common.ps1; . .\\tools\\lib\\server-settings.ps1; ";
    private readonly string _folder = Directory.CreateTempSubdirectory("bd-test-publish-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public async Task Everything_that_must_not_leave_this_computer_is_found_and_no_value_is_shown()
    {
        string[] wrong =
        [
            "xunit.core.dll", "Microsoft.AspNetCore.Mvc.Testing.dll", "SmtpServer.dll", "ClosedXML.dll", "BragaDesk.UnitTests.dll", "BragaDesk.ResetPassword.dll",
            "launchSettings.json", "Properties/launchSettings.example.json", "appsettings.Development.json", "seed/a.txt", "node_modules/a.js",
            "wwwroot/maple-county-prospects.xlsx", "customers.csv", "old.dump", "localhost-key.pem", "keys.pfx", ".env", "wwwroot/main.js.map",
        ];
        string[] fine = ["BragaDesk.API.dll", "appsettings.json", "wwwroot/index.html", "wwwroot/help/import-example.xlsx", "wwwroot/main-ABCD1234.js", "logs/readme.txt", "LICENSE.md"];
        foreach (var file in wrong.Concat(fine))
        {
            Put(file, "{}");
        }

        Put("notes.txt", "key sk-ant-" + "api03-Zq7Zq7Zq7Zq7Zq7Zq7");
        Put("wwwroot/chunk-ABCD1234.js", "x='my-Zq7-local-signing-key'");
        Put("BragaDesk.Infrastructure.dll", "BragaDesk.Infrastructure.DevFakes");
        Put("web.config", "my-Zq7-local-signing-key Password=" + Secret);

        var run = await PowerShellScript.RunAsync(
            Load + $"$found = Find-PublishProblems '{_folder}' @{{ 'Jwt__SigningKey#0' = 'my-Zq7-local-signing-key'; 'the database password' = 'Password={Secret}' }}; $found | ForEach-Object {{ \"FOUND $_\" }}");

        Assert.True(run.ExitCode == 0, run.Errors);
        var found = run.Output.Split('\n').Where(l => l.StartsWith("FOUND ", StringComparison.Ordinal)).Select(l => l[6..].Split("  ")[0].Trim()).ToHashSet();
        var expected = wrong.Append("notes.txt").Append("wwwroot/chunk-ABCD1234.js").Append("BragaDesk.Infrastructure.dll").Append("web.config").Select(f => f.Replace('/', '\\'));
        Assert.Equal(expected.Order(StringComparer.Ordinal), found.Order(StringComparer.Ordinal));
        Assert.DoesNotContain("Zq7", run.Output); // the database password of web.config is meant to be there, and is not reported
    }

    [Fact]
    public async Task Web_config_gets_the_values_exactly_and_names_what_is_missing()
    {
        const string connection = "Host=h;Password=" + "\"a<b>&'c;é\"";
        var settings = Path.Combine(_folder, "server.json");
        var made = Path.Combine(_folder, "web.config");
        await File.WriteAllTextAsync(settings, JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["ConnectionStrings__DefaultConnection"] = connection, ["Jwt__Issuer"] = "CHANGE_ME", ["Auth__AllowRegistration"] = true, ["Database__MaxConnections"] = 5,
        }));

        var run = await PowerShellScript.RunAsync(
            Load + $"$missing = Write-WebConfig .\\tools\\server\\web.config '{made}' (Read-ServerSettings '{settings}'); \"MISSING $($missing -join ',')\"");

        Assert.True(run.ExitCode == 0, run.Errors);
        Assert.Contains("MISSING Client__Origin,DataProtection__KeysPath,Jwt__Audience,Jwt__Issuer,Jwt__SigningKey", run.Output);
        Assert.DoesNotContain("Host=h", run.Output + run.Errors);
        var core = XDocument.Load(made).Descendants("aspNetCore").Single();
        Assert.Equal(("dotnet", ".\\BragaDesk.API.dll", "inprocess", "false"), ((string?)core.Attribute("processPath"), (string?)core.Attribute("arguments"), (string?)core.Attribute("hostingModel"), (string?)core.Attribute("stdoutLogEnabled")));
        var values = core.Descendants("environmentVariable").ToDictionary(v => (string)v.Attribute("name")!, v => (string)v.Attribute("value")!);
        Assert.Equal((connection, "Production", "true", "5"), (values["ConnectionStrings__DefaultConnection"], values["ASPNETCORE_ENVIRONMENT"], values["Auth__AllowRegistration"].ToLowerInvariant(), values["Database__MaxConnections"]));
    }

    [Fact]
    public async Task The_demo_needs_no_folder_for_keys_and_its_web_config_holds_no_secret_it_never_uses()
    {
        var settings = Path.Combine(_folder, "server.json");
        var made = Path.Combine(_folder, "web.config");
        var values = new Dictionary<string, string> { ["Demo__Enabled"] = "true", ["Anthropic__ApiKey"] = "Zq7key", ["DataProtection__KeysPath"] = "C:\\Zq7keys", ["Client__Origin"] = "https://demo.example" };
        foreach (var demo in new[] { "true", "false" })
        {
            values["Demo__Enabled"] = demo;
            await File.WriteAllTextAsync(settings, JsonSerializer.Serialize(values));
            var run = await PowerShellScript.RunAsync(
                Load + $"$v = Read-ServerSettings '{settings}'; $missing = Write-WebConfig .\\tools\\server\\web.config '{made}' $v; \"MISSING $($missing -join ',')\"; \"UNUSED $(@(Get-UnusedDemoSettings $v) -join ',')\"");

            Assert.True(run.ExitCode == 0, run.Errors);
            Assert.Contains("MISSING ConnectionStrings__DefaultConnection,Jwt__Audience,Jwt__Issuer,Jwt__SigningKey", run.Output);
            Assert.Equal(demo == "true", run.Output.Contains("UNUSED Anthropic__ApiKey,DataProtection__KeysPath"));
            Assert.Equal(demo == "false", (await File.ReadAllTextAsync(made)).Contains("Zq7"));
        }
    }

    [Fact]
    public async Task A_settings_file_with_a_mistake_is_never_quoted()
    {
        var settings = Path.Combine(_folder, "server.json");
        await File.WriteAllTextAsync(settings, "{ \"Jwt__SigningKey\": \"Zq7secret\", oops Zq7secret }");

        var run = await PowerShellScript.RunAsync(Load + $"Read-ServerSettings '{settings}'");

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains("could not be read", run.Errors);
        Assert.DoesNotContain("Zq7", run.Output + run.Errors);
    }

    [Fact]
    public void The_example_settings_have_no_real_value_and_every_required_name()
    {
        var path = Path.Combine(Import.ImportFiles.RepositoryRoot, "docs", "server-settings.example.json");
        var values = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;

        Assert.All(
            new[] { "ConnectionStrings__DefaultConnection", "Client__Origin", "Jwt__Issuer", "Jwt__Audience", "Jwt__SigningKey", "DataProtection__KeysPath" },
            name => Assert.Contains("CHANGE_ME", values[name]));
        Assert.True(API.Options.ProxyOptions.TryParse(values["Proxy__Networks"], out var networks));
        Assert.Equal(22, networks.Count);
        Assert.Equal("false", values["Demo__Enabled"]);
    }

    private void Put(string name, string content)
    {
        var path = Path.Combine(_folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }
}

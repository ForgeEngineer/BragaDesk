using System.Text.Json;
using System.Xml.Linq;

namespace BragaDesk.IntegrationTests.Hosting;

/// <summary>tools/publish.ps1, unchanged, with invented answers and without really building (<see cref="ScriptLab"/>).</summary>
[Collection("One at a time: much work for the computer")]
public sealed class PublishScriptTests : IDisposable
{
    private const string Good = "Host=db.x.example;Port=5432;Database=try_it;Username=demo_user;Password=" + "zq7Secret";
    private readonly ScriptLab _lab = new();

    public void Dispose() => _lab.Dispose();

    [Fact]
    public async Task The_demo_asks_two_things_once_and_then_nothing()
    {
        var path = Path.Combine(_lab.UserFolder, "BragaDesk-demo-settings.json");
        var first = await _lab.RunAsync(
            "publish.ps1 -Demo", "http://try.x.example", "https://localhost:4200", "https://try.x.example/app", "try.x.example/",
            Good.Replace("db.x.example", "localhost"), Good.Replace("try_it", "bragadesk"), Good.Replace("zq7Secret", "[YOUR-PASSWORD]"), Good);

        Assert.True(first.ExitCode == 0, first.Output);
        Assert.Contains("must start with https://", first.Output);
        Assert.Contains("the address of your own computer", first.Output);
        Assert.Contains("nothing after the name", first.Output);
        Assert.Contains("The database is on localhost", first.Output);
        Assert.Contains("The database is called bragadesk", first.Output);
        Assert.Contains("still has example text for the password", first.Output);
        Assert.Contains(path, first.Output); // it says where the settings are

        var settings = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(path))!;
        Assert.Equal((Good, "https://try.x.example", "true"), (settings["ConnectionStrings__DefaultConnection"], settings["Client__Origin"], settings["Demo__Enabled"]));
        Assert.Equal(48, Convert.FromBase64String(settings["Jwt__SigningKey"]).Length);
        Assert.DoesNotContain(settings.Values, v => v.Contains("CHANGE_ME"));
        Assert.DoesNotContain("DataProtection__KeysPath", settings.Keys);
        Assert.Equal(settings, Published(1));
        AssertEnds(first.Output, settings, "Upload what is inside this folder", "https://try.x.example and press Look around");

        var saved = await File.ReadAllBytesAsync(path);
        var second = await _lab.RunAsync("publish.ps1 -Demo");
        Assert.True(second.ExitCode == 0, second.Output);
        Assert.DoesNotContain("ASKED", second.Output);
        Assert.Equal(saved, await File.ReadAllBytesAsync(path));
        Assert.Equal(settings, Published(2));
        AssertEnds(second.Output, settings, "Upload app_offline.htm", "over the old files", "Delete app_offline.htm");
    }

    [Fact]
    public async Task A_normal_installation_asks_three_things_and_has_a_file_of_its_own()
    {
        var path = Path.Combine(_lab.UserFolder, "BragaDesk-server-settings.json");
        var first = await _lab.RunAsync("publish.ps1", "https://app.x.example", Good.Replace("try_it", "bragadesk"), "keys", "D:\\sites\\app-keys");

        Assert.True(first.ExitCode == 0, first.Output);
        Assert.Contains("Write a full path", first.Output);
        var settings = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(path))!;
        Assert.Equal(("D:\\sites\\app-keys", "false", "true"), (settings["DataProtection__KeysPath"], settings["Demo__Enabled"], settings["Auth__AllowRegistration"]));
        Assert.DoesNotContain(settings.Values, v => v.Contains("CHANGE_ME"));
        Assert.Equal(settings, Published(1));
        AssertEnds(first.Output, settings, "Upload what is inside", "press Create an account", "Write false for Auth__AllowRegistration");

        // The two never get mixed up, and a file that was spoiled by hand is not published.
        File.Copy(path, path.Replace("server", "demo"));
        Assert.Contains("not the settings of a demo", (await _lab.RunAsync("publish.ps1 -Demo")).Output.ReplaceLineEndings(string.Empty));
        await File.WriteAllTextAsync(path, (await File.ReadAllTextAsync(path)).Replace("zq7Secret", "CHANGE_ME"));
        var spoiled = await _lab.RunAsync("publish.ps1");
        Assert.NotEqual(0, spoiled.ExitCode);
        Assert.Contains("still has example text for the password", spoiled.Output.ReplaceLineEndings(string.Empty));
        Assert.Empty(_lab.Called);
    }

    [Fact]
    public async Task With_a_settings_file_it_asks_nothing_and_names_what_is_missing()
    {
        var path = Path.Combine(_lab.UserFolder, "mine.json");
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new Dictionary<string, string> { ["Client__Origin"] = "https://app.x.example", ["Jwt__Issuer"] = "CHANGE_ME" }));

        var run = await _lab.RunAsync($"publish.ps1 -Settings '{path}'");

        Assert.True(run.ExitCode == 0, run.Output);
        Assert.DoesNotContain("ASKED", run.Output);
        AssertEnds(run.Output, [], "Fill in ConnectionStrings__DefaultConnection, DataProtection__KeysPath, Jwt__Audience, Jwt__Issuer, Jwt__SigningKey");
        Assert.Single(Directory.GetFiles(_lab.UserFolder)); // it saved nothing of its own
    }

    [Fact]
    public async Task A_connection_string_is_checked_without_being_quoted()
    {
        (string Text, bool IsDemo, string? Problem)[] cases =
        [
            (Good, true, null), (Good, false, null), (Good + ";SSL Mode=Require", true, null),
            ("Server=db.x.example;DB=d;User Id=u;Pwd=" + "a<b>[c]", true, null), ("Host=[2001:db8::7]:5432;Database=d;Username=u;Password=" + "zq7x", true, null),
            (Good.Replace("db.x.example", "localhost"), false, null), (Good.Replace("try_it", "bragadesk"), false, null),
            (string.Empty, true, "is empty"), ("zq7", false, "can't be read"), ("postgresql://zq7:zq7@db.x.example/zq7", true, "starts with postgresql://"),
            ("Host=zq7;Database=zq7;Username=zq7", false, "no password"), ("Database=zq7;Username=zq7;Password=" + "zq7x", false, "no server"), ("Host=zq7;Username=zq7;Password=" + "zq7x", false, "no database"),
            (Good.Replace("zq7Secret", "CHANGE_ME"), false, "example text for the password"), (Good.Replace("db.x.example", "your-host"), false, "example text for the server"),
            (Good.Replace("zq7Secret", "<password>"), false, "example text for the password"), (Good.Replace("db.x.example", "..."), false, "example text for the server"),
            (Good.Replace("try_it", "BragaDesk"), true, "is called bragadesk"),
            .. new[] { "LocalHost", "localhost:5433", "127.0.0.1", "127.1.2.3", "::1", "[::1]:5432", "::ffff:127.0.0.1", "0.0.0.0", ".", "db.x.example,localhost", Environment.MachineName }
                .Select(host => (Good.Replace("db.x.example", host), true, (string?)"on localhost")),
        ];

        var run = await PowerShellScript.RunAsync(
            """
            . .\tools\lib\common.ps1; . .\tools\lib\server-settings.ps1
            foreach ($case in ($env:BD_TEST_CASES | ConvertFrom-Json)) { "> $(Get-ConnectionProblem $case.Item1 $case.Item2 $false)" }
            """,
            environment: new() { ["BD_TEST_CASES"] = JsonSerializer.Serialize(cases.Select(c => new { Item1 = c.Text, Item2 = c.IsDemo })) });

        Assert.True(run.ExitCode == 0, run.Errors);
        Assert.DoesNotContain("zq7", run.Output, StringComparison.OrdinalIgnoreCase);
        var said = run.Output.Split('\n').Where(l => l.StartsWith('>')).Select(l => l[1..].Trim()).ToList();
        Assert.Equal(cases.Length, said.Count);
        Assert.All(cases.Zip(said), c =>
        {
            if (c.First.Problem is null)
            {
                Assert.Equal(string.Empty, c.Second);
            }
            else
            {
                Assert.Contains(c.First.Problem, c.Second);
            }
        });
    }

    /// <summary>The settings in the web.config of the newest folder, which is the only new one.</summary>
    private Dictionary<string, string> Published(int count)
    {
        var folders = Directory.GetDirectories(_lab.InProject("publish")).OrderBy(Directory.GetCreationTimeUtc).ToList();
        Assert.Equal(count, folders.Count);
        Assert.True(File.Exists(Path.Combine(folders[^1], "wwwroot", "index.html")));
        return XDocument.Load(Path.Combine(folders[^1], "web.config")).Descendants("environmentVariable")
            .Where(v => (string)v.Attribute("name")! != "ASPNETCORE_ENVIRONMENT").ToDictionary(v => (string)v.Attribute("name")!, v => (string)v.Attribute("value")!);
    }

    /// <summary>The last thing it prints is what to do, in three lines at most, and nothing private is anywhere in it.</summary>
    private static void AssertEnds(string output, Dictionary<string, string> settings, params string[] steps)
    {
        var last = output.TrimEnd().ReplaceLineEndings("\n").Split("\n\n")[^1].Split('\n');
        Assert.InRange(last.Length, 1, 3);
        Assert.All(steps.Select((step, i) => (step, i)), s => Assert.Contains(s.step, last[s.i]));
        Assert.DoesNotContain("zq7", output, StringComparison.OrdinalIgnoreCase);
        if (settings.TryGetValue("Jwt__SigningKey", out var key))
        {
            Assert.DoesNotContain(key, output);
        }
    }
}

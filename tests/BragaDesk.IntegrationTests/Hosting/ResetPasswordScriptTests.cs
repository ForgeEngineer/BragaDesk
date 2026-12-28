using System.Net;
using System.Text.Json;
using BragaDesk.Domain.Common;
using BragaDesk.IntegrationTests.Auth;
using BragaDesk.IntegrationTests.Postgres;
using BragaDesk.IntegrationTests.Team;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Hosting;

/// <summary>tools/reset-password.ps1, unchanged, with a settings file that leads to the database of this run.</summary>
public sealed class ResetPasswordScriptTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    [Fact]
    public async Task The_only_manager_gets_one_link_that_works_once_for_an_hour()
    {
        var folder = Directory.CreateTempSubdirectory("bd-test-settings-");
        try
        {
            var settings = Path.Combine(folder.FullName, "server.json");
            await File.WriteAllTextAsync(settings, JsonSerializer.Serialize(new Dictionary<string, string>
            {
                ["ConnectionStrings__DefaultConnection"] = TestDatabase.ConnectionString, ["Client__Origin"] = "https://app.x.example/",
            }));
            var client = factory.CreateBareClient();
            var sam = await AuthHttp.RegisterNewAsync(client);

            var first = await LinkAsync(settings, sam.Email);
            var link = await LinkAsync(settings, $" {sam.Email.ToUpperInvariant()} ");
            await ProblemAsync(await client.PostAsJsonAsync("/api/v1/auth/reset/open", new { token = first }), HttpStatusCode.NotFound, "auth.link_not_valid"); // the newer one replaced it

            // One hour, and in the database only the hash.
            var row = await factory.QueryDbAsync(db => db.TeamLinks.IgnoreQueryFilters().SingleAsync(l => l.Email == sam.Email));
            Assert.InRange(row.ExpiresUtc - DateTime.UtcNow, TimeSpan.FromMinutes(55), TimeSpan.FromMinutes(60));
            Assert.Equal(UserRoles.Owner, row.Role);
            Assert.DoesNotContain(link, JsonSerializer.Serialize(row));
            Assert.Equal(HttpStatusCode.OK, (await AuthHttp.LoginAsync(client, sam.Email)).StatusCode); // the old password still works

            const string next = "An0ther-Horse-Battery";
            var done = await client.PostAsJsonAsync("/api/v1/auth/reset", new { token = link, password = next });
            Assert.True(done.IsSuccessStatusCode, await done.Content.ReadAsStringAsync());
            await ProblemAsync(await client.PostAsJsonAsync("/api/v1/auth/reset", new { token = link, password = next }), HttpStatusCode.NotFound, "auth.link_not_valid");
            Assert.Equal(HttpStatusCode.Unauthorized, (await AuthHttp.LoginAsync(client, sam.Email)).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await AuthHttp.LoginAsync(client, sam.Email, next)).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await AuthHttp.RefreshAsync(client, sam.RefreshToken)).StatusCode); // other devices are signed out

            // After an hour it is over.
            var late = await LinkAsync(settings, sam.Email);
            factory.Clock.Set(DateTime.UtcNow.AddMinutes(61));
            try
            {
                await ProblemAsync(await client.PostAsJsonAsync("/api/v1/auth/reset/open", new { token = late }), HttpStatusCode.NotFound, "auth.link_not_valid");
            }
            finally
            {
                factory.Clock.Reset();
            }

            var nobody = await RunAsync(settings, "nobody@x.example");
            Assert.Equal(1, nobody.ExitCode);
            Assert.DoesNotContain("reset#", nobody.Output);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task A_settings_file_inside_the_repository_is_refused()
    {
        var run = await PowerShellScript.RunAsync("& .\\tools\\reset-password.ps1 -Email x@x.example -Settings docs\\server-settings.example.json");

        Assert.Equal(1, run.ExitCode);
        Assert.Contains("inside the repository", run.Errors);
    }

    private static async Task<string> LinkAsync(string settings, string email)
    {
        var run = await RunAsync(settings, email);
        Assert.True(run.ExitCode == 0, run.Output + run.Errors);
        var line = Assert.Single(run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); // the link and nothing else
        Assert.StartsWith("https://app.x.example/reset#", line);
        return line[(line.IndexOf('#', StringComparison.Ordinal) + 1)..];
    }

    private static Task<(int ExitCode, string Output, string Errors)> RunAsync(string settings, string email) =>
        PowerShellScript.RunAsync($"& .\\tools\\reset-password.ps1 -Email '{email}' -Settings '{settings}'; exit $LASTEXITCODE");
}

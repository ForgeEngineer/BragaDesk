using System.Net;
using System.Text.Json;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.IntegrationTests.Persistence;
using BragaDesk.IntegrationTests.Postgres;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace BragaDesk.IntegrationTests.Hosting;

/// <summary>tools/dev.ps1, unchanged, up to the moment it would start the app (<see cref="ScriptLab"/>).</summary>
[Collection("One at a time: much work for the computer")]
public sealed class DevScriptTests : IDisposable
{
    private const string Older = "20261226163153_AddWelcome";
    private readonly ScriptLab _lab = new();
    private readonly List<string> _databases = [];

    public void Dispose()
    {
        _lab.Dispose();
        NpgsqlConnection.ClearAllPools();
        _databases.ForEach(TestDatabase.DropSeparate);
    }

    [Fact]
    public async Task The_first_day_it_asks_for_the_password_makes_the_settings_and_goes_on_and_later_it_asks_nothing()
    {
        var (name, connectionString) = TestDatabase.NameSeparate();
        _databases.Add(name);
        var password = new NpgsqlConnectionStringBuilder(connectionString).Password!;
        _lab.PutExample(connectionString);

        var first = await _lab.RunAsync("dev.ps1 -NoBrowser", "", password);

        Assert.Contains("did not accept this password", first.Output);
        Assert.Contains("dotnet run", _lab.Called); // it went on to start the app
        Assert.DoesNotContain(password, first.Output);
        var made = await File.ReadAllTextAsync(_lab.LaunchSettings);
        Assert.Equal(made, await File.ReadAllTextAsync(Path.Combine(_lab.UserFolder, "BragaDesk-launchSettings-copy.json")));
        Assert.True(Directory.Exists(Path.Combine(_lab.UserFolder, "BragaDesk-keys")));

        // Both profiles are complete; only the key of the AI is left to whoever wants one.
        using var json = JsonDocument.Parse(made);
        var profiles = json.RootElement.GetProperty("profiles").EnumerateObject().Select(p => p.Value.GetProperty("environmentVariables")).ToList();
        Assert.Equal(2, profiles.Count);
        Assert.All(profiles, p => Assert.Equal(["Anthropic__ApiKey"], p.EnumerateObject().Where(v => v.Value.GetString()!.Contains("CHANGE_ME")).Select(v => v.Name)));
        var signingKey = profiles[0].GetProperty("Jwt__SigningKey").GetString()!;
        Assert.Equal(48, Convert.FromBase64String(signingKey).Length);
        Assert.DoesNotContain(signingKey, first.Output);
        Assert.Equal(Path.Combine(_lab.UserFolder, "BragaDesk-keys"), profiles[1].GetProperty("DataProtection__KeysPath").GetString());

        // The app can really start with it, and makes the database.
        var written = profiles[1].GetProperty("ConnectionStrings__DefaultConnection").GetString()!;
        using (var app = new BragaDeskApiFactory { Database = written })
        {
            Assert.Equal(HttpStatusCode.OK, (await app.CreateClient().GetAsync("/api/v1/auth/registration")).StatusCode);
        }

        Assert.True(TestDatabase.Exists(name));

        var second = await _lab.RunAsync("dev.ps1 -NoBrowser");
        Assert.Contains("dotnet run", _lab.Called);
        Assert.DoesNotContain("ASKED", second.Output);
        Assert.Equal(made, await File.ReadAllTextAsync(_lab.LaunchSettings));
    }

    [Theory]
    [InlineData("p;a'ss \"w\\ord&<$1>")]
    [InlineData("señha-ß")]
    public async Task Any_password_arrives_as_it_is(string password)
    {
        var run = await PowerShellScript.RunAsync(
            $$"""
            . .\tools\lib\common.ps1
            $env:USERPROFILE = '{{_lab.UserFolder}}'
            function Test-ServerAnswers { $true }
            function Read-Secret { [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{{Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(password))}}')) }
            function Read-Postgres { '1' }
            New-LaunchSettings '{{_lab.LaunchSettings}}' '{{Path.Combine(_lab.UserFolder, "copy.json")}}'
            """.Replace("New-LaunchSettings", $"Copy-Item .\\src\\BragaDesk.API\\Properties\\launchSettings.example.json '{Path.GetDirectoryName(_lab.LaunchSettings)}'\nNew-LaunchSettings"));

        Assert.True(run.ExitCode == 0, run.Errors);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(_lab.LaunchSettings));
        var written = new NpgsqlConnectionStringBuilder(json.RootElement.GetProperty("profiles").GetProperty("https").GetProperty("environmentVariables").GetProperty("ConnectionStrings__DefaultConnection").GetString());
        Assert.Equal(("localhost", 5432, "bragadesk", "postgres", password), (written.Host, written.Port, written.Database, written.Username, written.Password));
    }

    [Fact]
    public async Task Old_tables_with_data_are_backed_up_first_and_without_a_backup_nothing_starts_and_nothing_changes()
    {
        var database = await AtAsync(Older);
        await OldRows.FillAsync(database);
        var before = await DatabaseCopy.OfAsync(database);
        _lab.PutSettings(database);
        var settings = await File.ReadAllBytesAsync(_lab.LaunchSettings);

        // No place for the backup: a file is where the folder should be.
        await File.WriteAllTextAsync(Path.Combine(_lab.UserFolder, "taken"), "x");
        var failed = await _lab.RunAsync($"dev.ps1 -NoBrowser -BackupFolder '{Path.Combine(_lab.UserFolder, "taken")}'");
        Assert.NotEqual(0, failed.ExitCode);
        Assert.Contains("The backup failed, so nothing was started and nothing was changed.", Flat(failed.Output));
        Assert.Empty(_lab.Called);
        Assert.Equal(before, await DatabaseCopy.OfAsync(database));

        var run = await _lab.RunAsync($"dev.ps1 -NoBrowser -BackupFolder '{_lab.Backups}'");
        var backup = Assert.Single(Directory.GetFiles(_lab.Backups));
        Assert.Contains(backup, Flat(run.Output)); // it says where
        Assert.StartsWith("dotnet run", _lab.Called);
        Assert.Contains("there is a backup", _lab.Called); // already there when the app was started
        Assert.DoesNotContain(new NpgsqlConnectionStringBuilder(database).Password!, run.Output);
        Assert.Equal(settings, await File.ReadAllBytesAsync(_lab.LaunchSettings));

        // And it is a backup of the database as it was.
        var restored = Keep(TestDatabase.CreateEmpty());
        var restore = await PowerShellScript.RunAsync($$"""
            . .\tools\lib\common.ps1
            $s = Get-DatabaseSettings $env:BD_TEST_TARGET
            Invoke-Postgres pg_restore $s @("--dbname=$($s.Database)", '{{backup}}')
            """, environment: new() { ["BD_TEST_TARGET"] = restored });
        Assert.True(restore.ExitCode == 0, restore.Errors);
        Assert.Equal(before, await DatabaseCopy.OfAsync(restored));
    }

    [Fact]
    public async Task Without_data_or_without_changes_there_is_no_backup()
    {
        var emptyOld = await AtAsync(Older);
        var current = await AtAsync(null);
        await OldRows.FillAsync(current);
        var newer = await AtAsync(Older);
        await OldRows.FillAsync(newer);
        await DatabaseCopy.RunAsync(newer, "INSERT INTO \"__EFMigrationsHistory\" VALUES ('20990101000000_Future', '99.0.0')");

        foreach (var database in new[] { emptyOld, current, newer, Keep(TestDatabase.CreateEmpty()) })
        {
            _lab.PutSettings(database);
            await _lab.RunAsync($"dev.ps1 -NoBrowser -BackupFolder '{_lab.Backups}'");
            Assert.StartsWith("dotnet run", _lab.Called);
            Assert.False(Directory.Exists(_lab.Backups));
        }
    }

    [Fact]
    public async Task A_database_that_can_t_be_asked_stops_it_and_the_reason_is_shown()
    {
        _lab.PutSettings(new NpgsqlConnectionStringBuilder(TestDatabase.NameSeparate().ConnectionString) { Host = "127.0.0.1", Port = 1 }.ConnectionString);

        var run = await _lab.RunAsync("dev.ps1 -NoBrowser");

        Assert.NotEqual(0, run.ExitCode);
        Assert.Contains("nothing was started and nothing was changed", Flat(run.Output));
        Assert.Contains("Is PostgreSQL running?", Flat(run.Output));
        Assert.Empty(_lab.Called);
    }

    [Fact]
    public async Task The_script_knows_the_same_steps_as_the_app()
    {
        var run = await PowerShellScript.RunAsync(". .\\tools\\lib\\common.ps1; Get-KnownMigrations");
        await using var db = Open("Host=localhost;Database=none");

        Assert.Equal(db.Database.GetMigrations(), run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    /// <summary>Error messages are broken into lines by the width of a console that isn't there.</summary>
    private static string Flat(string text) => text.ReplaceLineEndings(string.Empty);

    private static AppDbContext Open(string connectionString) => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options, new TestTenant());

    private string Keep((string Name, string ConnectionString) made)
    {
        _databases.Add(made.Name);
        return made.ConnectionString;
    }

    private async Task<string> AtAsync(string? version)
    {
        var database = Keep(TestDatabase.CreateEmpty());
        await using var db = Open(database);
        await db.GetService<IMigrator>().MigrateAsync(version);
        return database;
    }
}

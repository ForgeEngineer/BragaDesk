using BragaDesk.Infrastructure.Persistence;
using BragaDesk.IntegrationTests.Persistence;
using BragaDesk.IntegrationTests.Postgres;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace BragaDesk.IntegrationTests.Hosting;

/// <summary>The file of tools/migration-script.ps1, run as pgAdmin runs it: the whole text at once.</summary>
public sealed class MigrationFileTests(MigrationFileTests.Made made) : IClassFixture<MigrationFileTests.Made>
{
    // The columns, indexes and rules of every table, to compare one database with another.
    private const string Shape = """
        SELECT string_agg(line, E'\n' ORDER BY line) FROM (
            SELECT concat_ws(' ', table_name, column_name, data_type, character_maximum_length, numeric_precision, numeric_scale, is_nullable, column_default) AS line FROM information_schema.columns WHERE table_schema = 'public'
            UNION ALL SELECT indexdef FROM pg_indexes WHERE schemaname = 'public'
            UNION ALL SELECT conrelid::regclass || ' ' || conname || ' ' || pg_get_constraintdef(oid) FROM pg_constraint WHERE connamespace = 'public'::regnamespace) AS all_lines
        """;

    [Fact]
    public async Task On_an_empty_database_it_makes_every_table_and_a_second_run_changes_nothing()
    {
        await WithDatabaseAsync(async (connectionString, expected) =>
        {
            await ExecuteAsync(connectionString, "DROP SCHEMA public CASCADE; CREATE SCHEMA public;");

            Assert.Equal(made.Newest, await ExecuteAsync(connectionString, made.Sql)); // what pgAdmin shows at the end
            Assert.Equal(expected, await ScalarAsync(connectionString, Shape));
            Assert.Equal(2L, await ScalarAsync(connectionString, "SELECT COUNT(*) FROM \"AspNetRoles\""));

            Assert.Equal(made.Newest, await ExecuteAsync(connectionString, made.Sql));
            Assert.Equal(expected, await ScalarAsync(connectionString, Shape));
            Assert.Equal(2L, await ScalarAsync(connectionString, "SELECT COUNT(*) FROM \"AspNetRoles\""));
        });
    }

    [Fact]
    public async Task On_an_older_one_with_rows_in_it_everything_stays_and_is_brought_up_to_date()
    {
        await WithDatabaseAsync(async (connectionString, expected) =>
        {
            await using (var db = Open(connectionString))
            {
                await db.GetService<IMigrator>().MigrateAsync("20261226163153_AddWelcome"); // before batch 10A
            }

            var (account, user, company) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
            await ExecuteAsync(connectionString, $"""
                INSERT INTO "Accounts" ("Id", "Name", "Modules", "TimeZoneId", "FollowUpCadenceDays", "FollowUpMaxAttempts", "StaleDealDays", "DailyNewContacts", "FocusTags", "AiEnabled", "AiDailyCapUsd", "AiMonthlyCapUsd", "NeverUseWords", "OptOutSentence", "CreatedUtc", "UpdatedUtc")
                VALUES ('{account}', 'Juniper Co', 1, 'America/New_York', 7, 3, 14, 5, '[]', false, 1, 10, '[]', 'x', now(), now());
                INSERT INTO "AspNetUsers" ("Id", "AccountId", "Name", "CreatedUtc", "UserName", "NormalizedUserName", "Email", "NormalizedEmail", "EmailConfirmed", "PhoneNumberConfirmed", "TwoFactorEnabled", "LockoutEnabled", "AccessFailedCount")
                VALUES ('{user}', '{account}', 'Sam', now(), 'sam@x.example', 'SAM@X.EXAMPLE', 'sam@x.example', 'SAM@X.EXAMPLE', false, false, false, true, 0);
                INSERT INTO "Companies" ("Id", "AccountId", "Name", "Status", "Source", "DoNotContact", "Tags", "IsDeleted", "CreatedUtc", "UpdatedUtc")
                VALUES ('{company}', '{account}', 'Cobblewick', 1, 7, false, '["east"]', false, now(), now());
                INSERT INTO "Activities" ("Id", "AccountId", "CompanyId", "Type", "Direction", "OccurredUtc", "Summary", "IsImported", "IsNoContact", "IsDeleted", "CreatedUtc", "UpdatedUtc")
                VALUES (gen_random_uuid(), '{account}', '{company}', 1, 1, now(), 'Called', false, false, false, now(), now());
                """);

            for (var run = 0; run < 2; run++)
            {
                Assert.Equal(made.Newest, await ExecuteAsync(connectionString, made.Sql));
                Assert.Equal(expected, await ScalarAsync(connectionString, Shape));
                Assert.Equal(1L, await ScalarAsync(connectionString, "SELECT COUNT(*) FROM \"Companies\" WHERE \"Name\" = 'Cobblewick' AND \"Tags\" = '[\"east\"]'"));

                // Also what the step does with old rows: the only user did it, and is in charge.
                Assert.Equal(user, await ScalarAsync(connectionString, "SELECT \"ByUserId\" FROM \"Activities\""));
                Assert.Equal(user, await ScalarAsync(connectionString, "SELECT \"InChargeUserId\" FROM \"Companies\""));
            }
        });
    }

    [Fact]
    public void The_file_is_plain_text_that_leads_to_no_database()
    {
        Assert.StartsWith("-- The tables of BragaDesk", made.Sql);
        Assert.NotEqual(0xEF, made.FirstByte); // no invisible mark
        Assert.DoesNotContain("Password", made.Sql.Replace("PasswordHash", string.Empty, StringComparison.Ordinal).Replace("ProtectedPassword", string.Empty, StringComparison.Ordinal));
        Assert.DoesNotContain("DROP DATABASE", made.Sql, StringComparison.OrdinalIgnoreCase);
    }

    private static AppDbContext Open(string connectionString) => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options, new TestTenant());

    private static async Task WithDatabaseAsync(Func<string, string, Task> test)
    {
        var (name, connectionString) = TestDatabase.CreateSeparate(); // with the real migrations: how it has to look at the end
        try
        {
            await test(connectionString, (string)(await ScalarAsync(connectionString, Shape))!);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            TestDatabase.DropSeparate(name);
        }
    }

    /// <summary>The whole text as one query without parameters; the first value of its last result.</summary>
    private static async Task<object?> ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        object? last = null;
        do
        {
            while (await reader.ReadAsync())
            {
                last = reader.GetValue(0);
            }
        }
        while (await reader.NextResultAsync());
        return last;
    }

    private static async Task<object?> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }

    /// <summary>The script runs once for all of these tests.</summary>
    public sealed class Made : IAsyncLifetime
    {
        public string Sql { get; private set; } = string.Empty;

        public byte FirstByte { get; private set; }

        public string Newest { get; private set; } = string.Empty;

        public async Task InitializeAsync()
        {
            var path = Path.Combine(Path.GetTempPath(), $"bd-test-{Guid.NewGuid():N}.sql");
            try
            {
                var run = await PowerShellScript.RunAsync($"& .\\tools\\migration-script.ps1 -Output '{path}'");
                Assert.True(run.ExitCode == 0 && File.Exists(path), run.Output + run.Errors);
                FirstByte = (await File.ReadAllBytesAsync(path))[0];
                Sql = await File.ReadAllTextAsync(path);
                await using var db = Open("Host=localhost;Database=none");
                Newest = db.Database.GetMigrations().Last();
            }
            finally
            {
                File.Delete(path);
            }
        }

        public Task DisposeAsync() => Task.CompletedTask;
    }
}

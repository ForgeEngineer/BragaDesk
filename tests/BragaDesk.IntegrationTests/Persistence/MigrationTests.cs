using BragaDesk.Infrastructure.Persistence;
using BragaDesk.IntegrationTests.Postgres;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BragaDesk.IntegrationTests.Persistence;

/// <summary>The migrations against PostgreSQL: the run database was created empty and migrated with them.</summary>
public sealed class MigrationTests
{
    [Fact]
    public void Model_has_no_changes_missing_from_the_migrations()
    {
        using var db = TestDb.CreateContext(accountId: null);

        Assert.False(
            db.Database.HasPendingModelChanges(),
            "The model differs from the latest migration snapshot. Add a migration with tools/ef.ps1.");
    }

    [Fact]
    public void All_migrations_applied_cleanly_to_the_empty_run_database()
    {
        using var db = TestDb.CreateContext(accountId: null);

        Assert.Empty(db.Database.GetPendingMigrations());
        Assert.Equal(db.Database.GetMigrations(), db.Database.GetAppliedMigrations());
        Assert.NotEmpty(db.Database.GetAppliedMigrations());
    }

    [Fact]
    public async Task Tags_columns_are_jsonb_in_the_database()
    {
        await using var connection = new NpgsqlConnection(TestDatabase.ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            """
            SELECT table_name, data_type FROM information_schema.columns
            WHERE table_schema = 'public' AND column_name IN ('Tags', 'FocusTags', 'NeverUseWords') ORDER BY table_name
            """,
            connection);
        await using var reader = await command.ExecuteReaderAsync();

        var columns = new List<(string, string)>();
        while (await reader.ReadAsync())
        {
            columns.Add((reader.GetString(0), reader.GetString(1)));
        }

        Assert.Equal([("Accounts", "jsonb"), ("Accounts", "jsonb"), ("Companies", "jsonb"), ("People", "jsonb")], columns);
    }

    [Fact]
    public void Run_database_names_carry_their_creation_time_and_nothing_else_qualifies_for_cleanup()
    {
        var created = TestDatabase.CreatedAt(TestDatabase.Name);
        Assert.NotNull(created);
        Assert.InRange(DateTimeOffset.UtcNow - created.Value, TimeSpan.Zero, TimeSpan.FromHours(2));

        Assert.Null(TestDatabase.CreatedAt("bragadesk"));
        Assert.Null(TestDatabase.CreatedAt("postgres"));
        Assert.Null(TestDatabase.CreatedAt("bd_test_notaguid"));
        Assert.Null(TestDatabase.CreatedAt("bd_test_" + Guid.NewGuid().ToString("N"))); // v4: not ours
        Assert.Null(TestDatabase.CreatedAt("BD_TEST_" + Guid.CreateVersion7().ToString("N")));
    }
}

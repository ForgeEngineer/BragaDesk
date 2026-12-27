using BragaDesk.Infrastructure.Persistence;
using BragaDesk.IntegrationTests.Persistence;
using BragaDesk.IntegrationTests.Postgres;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace BragaDesk.IntegrationTests.Team;

/// <summary>
/// AddWhoDidItAndInCharge on a throwaway database of its own: back to the version before it, old rows as plain SQL, forward.
/// </summary>
public sealed class TeamMigrationTests
{
    private const string Before = "20261226163153_AddWelcome";
    private static readonly DateTime Then = new(2026, 11, 3, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task One_user_did_everything_two_users_stay_unknown_and_imports_are_nobodys()
    {
        var (name, connectionString) = TestDatabase.CreateSeparate();
        try
        {
            await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options, new TestTenant());
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync(Before);
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            var old = new Rows(connection);

            var one = await SeedAsync(old, users: 1);
            var two = await SeedAsync(old, users: 2);
            var none = await SeedAsync(old, users: 0);
            await migrator.MigrateAsync();

            // One user: everything but the import note.
            var sam = one.Users[0];
            Assert.Equal((Guid?)sam, await old.ReadAsync("Activities", "ByUserId", one.Call));
            Assert.Null(await old.ReadAsync("Activities", "ByUserId", one.ImportNote));
            Assert.Equal((Guid?)sam, await old.ReadAsync("Tasks", "CreatedByUserId", one.OpenTask));
            Assert.Equal((Guid?)sam, await old.ReadAsync("Tasks", "AssignedToUserId", one.OpenTask));
            Assert.Null(await old.ReadAsync("Tasks", "CompletedByUserId", one.OpenTask));
            Assert.Equal((Guid?)sam, await old.ReadAsync("Tasks", "CompletedByUserId", one.DoneTask));
            Assert.Equal((Guid?)sam, await old.ReadAsync("Snoozes", "UserId", one.Snooze));

            // In charge only where there was a real contact of ours.
            Assert.Equal((Guid?)sam, await old.ReadAsync("Companies", "InChargeUserId", one.Contacted));
            Assert.Equal((Guid?)sam, await old.ReadAsync("Companies", "InChargeUserId", one.ContactedThroughPerson));
            Assert.Equal((Guid?)sam, await old.ReadAsync("People", "InChargeUserId", one.AloneThroughDeal));
            Assert.Null(await old.ReadAsync("Companies", "InChargeUserId", one.OnlyImported));
            Assert.Null(await old.ReadAsync("Companies", "InChargeUserId", one.OnlyWroteToUs));
            Assert.Null(await old.ReadAsync("Companies", "InChargeUserId", one.OnlyCameBack));
            Assert.Null(await old.ReadAsync("People", "InChargeUserId", one.PersonAtCompany)); // the company decides
            Assert.Equal(Then, await old.UpdatedAsync("Companies", one.Contacted));

            // Two users, or none: never a guess.
            foreach (var other in new[] { two, none })
            {
                foreach (var (table, column) in new[]
                {
                    ("Activities", "ByUserId"), ("Tasks", "CreatedByUserId"), ("Tasks", "AssignedToUserId"), ("Tasks", "CompletedByUserId"),
                    ("Snoozes", "UserId"), ("Companies", "InChargeUserId"), ("People", "InChargeUserId"),
                })
                {
                    Assert.Equal(0, await old.FilledAsync(table, column, other.Account));
                }
            }

            // And back again: two people put the same company off, which the old version can't hold.
            await old.InsertAsync("Snoozes", ("AccountId", two.Account), ("CompanyId", two.Contacted), ("UserId", two.Users[0]), ("Reason", 5));
            await migrator.MigrateAsync(Before);
            Assert.Equal(1, await old.CountAsync("Snoozes", two.Account));
            Assert.Equal(6, await old.CountAsync("Activities", one.Account));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            TestDatabase.DropSeparate(name);
        }
    }

    private sealed record Seeded(
        Guid Account, Guid[] Users, Guid Contacted, Guid ContactedThroughPerson, Guid PersonAtCompany, Guid AloneThroughDeal, Guid OnlyImported, Guid OnlyWroteToUs,
        Guid OnlyCameBack, Guid Call, Guid ImportNote, Guid OpenTask, Guid DoneTask, Guid Snooze);

    private static async Task<Seeded> SeedAsync(Rows rows, int users)
    {
        var account = await rows.InsertAsync("Accounts", ("Name", "Old Co"));
        var ids = new List<Guid>();
        for (var i = 0; i < users; i++)
        {
            ids.Add(await rows.InsertAsync("AspNetUsers", ("AccountId", account), ("Name", $"U{i}"), ("NormalizedUserName", Guid.NewGuid().ToString())));
        }

        Task<Guid> Add(string table, params (string, object)[] values) => rows.InsertAsync(table, [("AccountId", account), .. values]);
        Task<Guid> Company(string name) => Add("Companies", ("Name", name), ("Status", 1), ("Source", 7));
        Task<Guid> Activity(string link, Guid id, int direction = 1, bool imported = false, bool noContact = false) =>
            Add("Activities", (link, id), ("Type", direction == 3 ? 4 : 1), ("Direction", direction), ("IsImported", imported), ("IsNoContact", noContact), ("Summary", "x"));

        var contacted = await Company("Contacted");
        var through = await Company("Through a person");
        var person = await Add("People", ("Name", "Odette"), ("CompanyId", through), ("Status", 1), ("Source", 7));
        var alone = await Add("People", ("Name", "Milo"), ("Status", 1), ("Source", 7));
        var deal = await Add("Deals", ("Title", "Roof"), ("PersonId", alone), ("Stage", 1));
        var imported = await Company("Imported");
        var wrote = await Company("Wrote to us");
        var cameBack = await Company("Came back");

        var call = await Activity("CompanyId", contacted);
        await Activity("PersonId", person);
        await Activity("DealId", deal);
        var note = await Activity("CompanyId", imported, direction: 3, imported: true);
        await Activity("CompanyId", wrote, direction: 2);
        await Activity("CompanyId", cameBack, noContact: true);
        var open = await Add("Tasks", ("Title", "Open"));
        var done = await Add("Tasks", ("Title", "Done"), ("CompletedUtc", Then));
        var snooze = await Add("Snoozes", ("CompanyId", contacted), ("Reason", 5));
        return new Seeded(account, [.. ids], contacted, through, person, alone, imported, wrote, cameBack, call, note, open, done, snooze);
    }

    /// <summary>Rows as plain SQL: the old tables are not the ones the code knows. Columns that must have a value get an empty one.</summary>
    private sealed class Rows(NpgsqlConnection connection)
    {
        public async Task<Guid> InsertAsync(string table, params (string Column, object Value)[] values)
        {
            var id = Guid.CreateVersion7();
            var all = values.ToDictionary(v => v.Column, v => v.Value);
            all["Id"] = id;
            foreach (var (column, type) in await RequiredAsync(table))
            {
                all.TryAdd(column, type switch
                {
                    "boolean" => false,
                    "integer" => 1,
                    "numeric" => 1m,
                    "uuid" => Guid.NewGuid(),
                    "date" => new DateOnly(2027, 1, 5),
                    "timestamp with time zone" => Then,
                    "jsonb" => "[]",
                    _ => table == "Accounts" && column == "TimeZoneId" ? "America/New_York" : string.Empty,
                });
            }

            await using var insert = new NpgsqlCommand(
                $"INSERT INTO \"{table}\" ({string.Join(", ", all.Keys.Select(k => $"\"{k}\""))}) VALUES ({string.Join(", ", all.Select((v, i) => v.Value is "[]" ? $"${i + 1}::jsonb" : $"${i + 1}"))})",
                connection);
            foreach (var value in all.Values)
            {
                insert.Parameters.Add(new NpgsqlParameter { Value = value });
            }

            await insert.ExecuteNonQueryAsync();
            return id;
        }

        public async Task<Guid?> ReadAsync(string table, string column, Guid id) => await ScalarAsync($"SELECT \"{column}\" FROM \"{table}\" WHERE \"Id\" = $1", id) as Guid?;

        public async Task<DateTime> UpdatedAsync(string table, Guid id) => (DateTime)(await ScalarAsync($"SELECT \"UpdatedUtc\" FROM \"{table}\" WHERE \"Id\" = $1", id))!;

        public async Task<long> FilledAsync(string table, string column, Guid account) =>
            (long)(await ScalarAsync($"SELECT COUNT(\"{column}\") FROM \"{table}\" WHERE \"AccountId\" = $1", account))!;

        public async Task<long> CountAsync(string table, Guid account) => (long)(await ScalarAsync($"SELECT COUNT(*) FROM \"{table}\" WHERE \"AccountId\" = $1", account))!;

        private async Task<object?> ScalarAsync(string sql, Guid id)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            command.Parameters.Add(new NpgsqlParameter { Value = id });
            return await command.ExecuteScalarAsync();
        }

        private async Task<List<(string Column, string Type)>> RequiredAsync(string table)
        {
            await using var command = new NpgsqlCommand(
                "SELECT column_name, data_type FROM information_schema.columns WHERE table_schema = 'public' AND table_name = $1 AND is_nullable = 'NO'", connection);
            command.Parameters.Add(new NpgsqlParameter { Value = table });
            await using var reader = await command.ExecuteReaderAsync();
            var columns = new List<(string, string)>();
            while (await reader.ReadAsync())
            {
                columns.Add((reader.GetString(0), reader.GetString(1)));
            }

            return columns;
        }
    }
}

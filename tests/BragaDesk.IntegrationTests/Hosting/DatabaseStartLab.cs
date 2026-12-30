using BragaDesk.Infrastructure.Persistence;
using BragaDesk.IntegrationTests.Persistence;
using BragaDesk.IntegrationTests.Postgres;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace BragaDesk.IntegrationTests.Hosting;

/// <summary>Throwaway databases of any earlier version, and the app started on them as on a server.</summary>
public abstract class DatabaseStartLab : IDisposable
{
    protected const string BeforeTeams = "20261226163153_AddWelcome";
    protected const string BeforeDemo = "20261227181811_AddTeamLinksAndDeactivation";
    protected const string BeforeNearestFirst = "20261228134612_AddDemo";
    protected const string BeforeNoReplyNeeded = "20261230133107_AddNearestFirst";
    protected const string Updating = "The database is being updated";

    protected List<string> Databases { get; } = [];
    protected List<string> Users { get; } = [];

    public void Dispose()
    {
        NpgsqlConnection.ClearAllPools();
        Databases.ForEach(TestDatabase.DropSeparate);
        Users.ForEach(TestDatabase.DropUser);
    }

    private protected static AppDbContext Open(string connectionString) => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options, new TestTenant());

    private protected static Server On(string database, bool isDemo = false, params (string Key, string Value)[] settings)
    {
        var server = new Server(settings);
        server.Factory.Database = database;
        server.Factory.IsDemo = isDemo;
        return server;
    }

    /// <summary>The database of the run was made with the real migrations: how every other one has to look.</summary>
    private protected static Task<string> ExpectedShapeAsync() => DatabaseCopy.ShapeOfAsync(TestDatabase.ConnectionString);

    private protected static async Task<int> CountAsync(string database, string table)
    {
        await using var db = Open(database);
        return await db.Database.SqlQueryRaw<int>("SELECT count(*)::int AS \"Value\" FROM \"" + table + "\"").SingleAsync();
    }

    private protected static void AssertNothingPrivate(string connectionString, string text)
    {
        var secret = new NpgsqlConnectionStringBuilder(connectionString);
        Assert.DoesNotContain(secret.Database!, text);
        Assert.DoesNotContain("Zq7", text);
        Assert.DoesNotContain("Password", text);
        if (secret.Password is { Length: > 4 } password) // "test" is part of other words
        {
            Assert.DoesNotContain(password, text);
        }
    }

    private protected string Keep((string Name, string ConnectionString) made)
    {
        Databases.Add(made.Name);
        return made.ConnectionString;
    }

    /// <summary>A database of this version (null: the newest) with a row in every table that people fill.</summary>
    private protected async Task<string> OldAsync(string? version)
    {
        var database = Keep(TestDatabase.CreateEmpty());
        await using (var db = Open(database))
        {
            await db.GetService<IMigrator>().MigrateAsync(version);
        }

        await OldRows.FillAsync(database);
        return database;
    }
}

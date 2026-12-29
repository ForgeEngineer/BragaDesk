using System.Text.Json;
using System.Text.RegularExpressions;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.Infrastructure.Persistence.Interceptors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace BragaDesk.IntegrationTests.Postgres;

/// <summary>
/// The one throwaway PostgreSQL database of a test run: <c>bd_test_{guid}</c>, created on first use, migrated with
/// the real migrations and dropped when the run ends (<see cref="PostgresTestFramework"/>). The server and
/// credentials come from <c>ConnectionStrings__DefaultConnection</c> in the API's launchSettings.json (as tools/ef.ps1 reads
/// it), or from the <c>BRAGADESK_TEST_PG</c> environment variable. The connection string is never printed.
/// Only databases named <c>bd_test_{32 hex}</c> are ever created or dropped.
/// </summary>
internal static partial class TestDatabase
{
    public const string OverrideVariable = "BRAGADESK_TEST_PG";
    public const string Prefix = "bd_test_";

    /// <summary>Leftovers of crashed runs older than this are dropped when a run starts.</summary>
    private static readonly TimeSpan LeftoverAge = TimeSpan.FromHours(24);

    // Lazy caches a failure too: an unreachable server fails every test with the same message, without retrying.
    private static readonly Lazy<string> Created = new(Create, LazyThreadSafetyMode.ExecutionAndPublication);

    private static readonly object DropLock = new();
    private static NpgsqlConnectionStringBuilder? _server;
    private static bool _dropped;

    /// <summary>The run database's name (not secret; useful when a run is inspected).</summary>
    public static string Name { get; } = Prefix + Guid.CreateVersion7().ToString("N");

    /// <summary>Connection string of the run database; creates and migrates it on first use.</summary>
    public static string ConnectionString => Created.Value;

    public static bool IsCreated => Created.IsValueCreated;

    public static AppDbContext CreateContext(Application.Interfaces.ITenantContext tenant, params IInterceptor[] interceptors) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(ConnectionString)
                .AddInterceptors(new AuditingSaveChangesInterceptor(TimeProvider.System))
                .AddInterceptors(interceptors)
                .Options,
            tenant);

    /// <summary>Drops the run database (idempotent). Called once at the end of the run.</summary>
    public static void Drop()
    {
        lock (DropLock)
        {
            if (_dropped || !Created.IsValueCreated || _server is null)
            {
                return;
            }

            _dropped = true;
            NpgsqlConnection.ClearAllPools();
            using var admin = OpenMaintenance(_server);
            DropDatabase(admin, Name);
        }
    }

    private static string Create()
    {
        var (server, source) = ReadServerSettings();
        _server = server;

        NpgsqlConnection admin;
        try
        {
            admin = OpenMaintenance(server);
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or ArgumentException)
        {
            throw new InvalidOperationException(
                $"Integration tests need a local PostgreSQL and could not connect to {server.Host}:{server.Port} " +
                $"(settings from {source}). Check that the PostgreSQL service is running, that ConnectionStrings__DefaultConnection " +
                $"in src/BragaDesk.API/Properties/launchSettings.json (or {OverrideVariable}) points at it with a valid " +
                $"user and password, and that the user may CREATE DATABASE. Cause: {ex.GetType().Name}: {ex.Message}",
                ex);
        }

        string connectionString;
        using (admin)
        {
            DropLeftovers(admin);
            connectionString = CreateDatabase(admin, server, Name);
        }

        // Backstop for runners that end without disposing the test framework.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => TryDrop();
        return connectionString;
    }

    /// <summary>Another throwaway database, for a test that cannot share the run's. The caller drops it.</summary>
    public static (string Name, string ConnectionString) CreateSeparate()
    {
        _ = ConnectionString;       // finds the server, or fails with the one clear message
        var name = Prefix + Guid.CreateVersion7().ToString("N");
        using var admin = OpenMaintenance(_server!);
        return (name, CreateDatabase(admin, _server!, name));
    }

    /// <summary>A name and its connection string; there is no such database yet. The caller drops it.</summary>
    public static (string Name, string ConnectionString) NameSeparate()
    {
        _ = ConnectionString;
        var name = Prefix + Guid.CreateVersion7().ToString("N");
        return (name, new NpgsqlConnectionStringBuilder(_server!.ConnectionString) { Database = name }.ConnectionString);
    }

    /// <summary>The same name with its hex digits in capital letters: for PostgreSQL another one.</summary>
    public static string InCapitals(string name) => Prefix + Checked(name)[Prefix.Length..].ToUpperInvariant();

    /// <summary>Another throwaway database without any table. The caller drops it.</summary>
    public static (string Name, string ConnectionString) CreateEmpty(string? owner = null, string? named = null)
    {
        var (name, connectionString) = NameSeparate();
        if (named is not null)
        {
            (name, connectionString) = (named, new NpgsqlConnectionStringBuilder(connectionString) { Database = named }.ConnectionString);
        }

        Administer($"CREATE DATABASE \"{Checked(name)}\"" + (owner is null ? string.Empty : $" OWNER \"{Checked(owner)}\""));
        return (name, connectionString);
    }

    /// <summary>A user of the server who may only sign in. The caller drops it, after its databases.</summary>
    public static string CreatePlainUser()
    {
        _ = ConnectionString;
        var name = Prefix + Guid.CreateVersion7().ToString("N");
        Administer($"CREATE ROLE \"{Checked(name)}\" LOGIN PASSWORD 'test' NOSUPERUSER NOCREATEDB NOCREATEROLE");
        return name;
    }

    public static void DropUser(string name) => Administer($"DROP ROLE IF EXISTS \"{Checked(name)}\"");

    public static void AllowConnections(string name, bool allowed) => Administer($"ALTER DATABASE \"{Checked(name)}\" WITH ALLOW_CONNECTIONS {allowed}");

    public static bool Exists(string name)
    {
        using var admin = OpenMaintenance(_server!);
        using var command = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM pg_database WHERE datname = $1)", admin) { Parameters = { new() { Value = name } } };
        return (bool)command.ExecuteScalar()!;
    }

    private static void Administer(string sql)
    {
        using var admin = OpenMaintenance(_server!);
        using var command = new NpgsqlCommand(sql, admin) { CommandTimeout = 180 };
        command.ExecuteNonQuery();
    }

    public static void DropSeparate(string name)
    {
        using var admin = OpenMaintenance(_server!);
        DropDatabase(admin, name);
    }

    private static string CreateDatabase(NpgsqlConnection admin, NpgsqlConnectionStringBuilder server, string name)
    {
        using (var create = new NpgsqlCommand($"CREATE DATABASE \"{Checked(name)}\"", admin))
        {
            create.ExecuteNonQuery();
        }

        var connectionString = new NpgsqlConnectionStringBuilder(server.ConnectionString) { Database = name }.ConnectionString;

        // The real migrations, exactly as `database update` would apply them (never EnsureCreated).
        using (var db = new AppDbContext(
                   new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options,
                   new Persistence.TestTenant()))
        {
            db.Database.SetCommandTimeout(180); // as in DropDatabase
            db.Database.Migrate();
        }

        return connectionString;
    }

    private static void TryDrop()
    {
        try
        {
            Drop();
        }
        catch
        {
            // Best effort at process exit; the next run drops leftovers older than 24 hours.
        }
    }

    /// <summary>Drops bd_test_ databases whose v7 guid says they were created more than 24 hours ago.</summary>
    private static void DropLeftovers(NpgsqlConnection admin)
    {
        var names = new List<string>();
        using (var list = new NpgsqlCommand("SELECT datname FROM pg_database WHERE datname LIKE 'bd\\_test\\_%'", admin))
        using (var reader = list.ExecuteReader())
        {
            while (reader.Read())
            {
                names.Add(reader.GetString(0));
            }
        }

        foreach (var name in names)
        {
            if (CreatedAt(name) is { } createdAt && DateTimeOffset.UtcNow - createdAt > LeftoverAge)
            {
                DropDatabase(admin, name);
            }
        }
    }

    /// <summary>The creation time a run database's name records (its guid is version 7), or null if it is not ours.</summary>
    internal static DateTimeOffset? CreatedAt(string name)
    {
        if (!RunDatabaseName().IsMatch(name))
        {
            return null;
        }

        var hex = name[Prefix.Length..];
        if (hex[12] != '7')
        {
            return null;
        }

        return DateTimeOffset.FromUnixTimeMilliseconds(Convert.ToInt64(hex[..12], 16));
    }

    private static void DropDatabase(NpgsqlConnection admin, string name)
    {
        using var drop = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{Checked(name)}\" WITH (FORCE)", admin);
        drop.CommandTimeout = 180; // it waits for the disk, which other test runs may keep busy
        drop.ExecuteNonQuery();
    }

    // The only names this class ever puts in CREATE/DROP: bd_test_ + 32 hex digits (capital ones only from InCapitals).
    private static string Checked(string name) =>
        RunDatabaseName().IsMatch(name) ? name : throw new InvalidOperationException("Refusing to touch a database not named bd_test_{guid}.");

    private static NpgsqlConnection OpenMaintenance(NpgsqlConnectionStringBuilder server)
    {
        // CREATE/DROP DATABASE run from the "postgres" maintenance database, never from the app's database.
        var admin = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(server.ConnectionString)
        {
            Database = "postgres",
            Pooling = false,
            Timeout = 5,
        }.ConnectionString);
        admin.Open();
        return admin;
    }

    private static (NpgsqlConnectionStringBuilder Server, string Source) ReadServerSettings()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable(OverrideVariable);
        if (!string.IsNullOrWhiteSpace(fromEnvironment))
        {
            return (Parse(fromEnvironment, OverrideVariable), OverrideVariable);
        }

        var path = LaunchSettingsPath()
            ?? throw new InvalidOperationException(
                $"Integration tests need PostgreSQL settings: src/BragaDesk.API/Properties/launchSettings.json was not found above {AppContext.BaseDirectory}, and {OverrideVariable} is not set.");

        using var json = JsonDocument.Parse(
            File.ReadAllText(path),
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

        // First profile that defines it, else the old name, like tools/lib/common.ps1.
        if (json.RootElement.TryGetProperty("profiles", out var profiles))
        {
            foreach (var name in new[] { "ConnectionStrings__DefaultConnection", "ConnectionStrings__Default" })
            {
                foreach (var profile in profiles.EnumerateObject())
                {
                    if (profile.Value.TryGetProperty("environmentVariables", out var variables)
                        && variables.TryGetProperty(name, out var value)
                        && value.GetString() is { Length: > 0 } connectionString)
                    {
                        return (Parse(connectionString, "launchSettings.json"), "launchSettings.json");
                    }
                }
            }
        }

        throw new InvalidOperationException(
            $"Integration tests need PostgreSQL settings: ConnectionStrings__DefaultConnection is not set in any profile of launchSettings.json, and {OverrideVariable} is not set.");
    }

    private static NpgsqlConnectionStringBuilder Parse(string connectionString, string source)
    {
        try
        {
            return new NpgsqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException)
        {
            // The message of the original exception could echo part of the string, so it is not included.
            throw new InvalidOperationException($"The PostgreSQL connection string from {source} could not be parsed.");
        }
    }

    private static string? LaunchSettingsPath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "BragaDesk.API", "Properties", "launchSettings.json");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    [GeneratedRegex("^bd_test_[0-9a-fA-F]{32}$")]
    private static partial Regex RunDatabaseName();
}

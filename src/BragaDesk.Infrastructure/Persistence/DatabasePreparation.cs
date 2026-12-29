using System.Reflection;
using BragaDesk.Application.Interfaces;
using BragaDesk.Infrastructure.Demo;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace BragaDesk.Infrastructure.Persistence;

/// <summary>Which database, and whether the app may create and update it (<c>Database__UpdateAtStart</c>).</summary>
public sealed record DatabaseTarget(string? ConnectionString, bool UpdateAtStart);

/// <summary>What came out of <see cref="DatabasePreparation"/>.</summary>
/// <param name="State">How the database is now.</param>
/// <param name="Refusal">Why the app must not work with it, in words for a person and without any value of a setting.</param>
/// <param name="Missing">Steps this version has and the database doesn't.</param>
/// <param name="IsNewer">The database has steps this version doesn't know. Then it is never changed.</param>
public sealed record DatabaseOutcome(DatabaseState State, string? Refusal = null, IReadOnlyList<string>? Missing = null, bool IsNewer = false);

/// <summary>
/// Makes the database ready for this version of the app: creates it, or brings its tables up to date. It looks first, and only
/// then changes anything. Everything it changes is ONE transaction, behind a lock that a second start waits for, so whatever goes
/// wrong the database is exactly as it was. A migration that can't run inside a transaction therefore doesn't work here.
/// </summary>
public sealed class DatabasePreparation(DatabaseTarget target, ILogger<DatabasePreparation> logger)
{
    public const string AnotherProgram =
        "This database holds tables of another program, so nothing was changed in it. BragaDesk needs a database of its own. "
        + "Create an empty database, write its name into ConnectionStrings:DefaultConnection, and start again";

    public const string CannotCreate =
        "There is no database with the name in ConnectionStrings:DefaultConnection, and its user may not create one. Create an empty database with this name, and start again";

    /// <summary>
    /// PostgreSQL takes capital and small letters in a name as different, so a name typed a little differently would silently
    /// become a second, empty database. The one text that names a database: without its name nobody could answer the question.
    /// It goes to the log and to start-problem.txt, never to a visitor.
    /// </summary>
    public static string SimilarName(string existing) =>
        $"There is already a database called \"{existing}\". Did you mean that one? If so, write its name exactly like this into "
        + "ConnectionStrings:DefaultConnection, with the same capital and small letters. If not, choose a name that differs in more than that. "
        + "Nothing was changed. Then start again";

    public const string CannotMakeTables =
        "The user in ConnectionStrings:DefaultConnection may not make or change tables in this database, so nothing was changed. "
        + "Make this user the owner of the database and of its tables, and start again";

    /// <summary>Any number, the same in every version: whoever changes the tables holds it.</summary>
    private const long LockKey = 0x42_72_61_67_61_44_62;

    /// <summary>For one command, also for waiting until another start is done.</summary>
    private const int CommandSeconds = 600;

    /// <summary>
    /// Tables somebody else made: where ours would go, or anywhere else when this user made them. What belongs to an extension
    /// or to the provider of the database (other schemas, other owners) doesn't count.
    /// </summary>
    private const string HasOtherTables =
        """
        SELECT EXISTS (
            SELECT 1 FROM pg_catalog.pg_class c JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
            WHERE c.relkind IN ('r', 'p', 'v', 'm', 'f') AND NOT (n.nspname = current_schema() AND c.relname = '__EFMigrationsHistory')
              AND n.nspname <> 'information_schema' AND n.nspname NOT LIKE 'pg\_%'
              AND (n.nspname = current_schema() OR c.relowner = (SELECT oid FROM pg_catalog.pg_roles WHERE rolname = current_user))
              AND NOT EXISTS (SELECT 1 FROM pg_catalog.pg_depend d WHERE d.classid = 'pg_catalog.pg_class'::regclass AND d.objid = c.oid AND d.deptype = 'e')
        ) AS "Value"
        """;

    /// <summary>
    /// Throws what the database says when it can't be asked. <paramref name="patience"/> ends the looking only: a change that has
    /// started is finished, also when the visitor who caused it is gone.
    /// </summary>
    public async Task<DatabaseOutcome> RunAsync(bool isDemo, DateTime utcNow, CancellationToken patience)
    {
        string? step = null;
        await using var db = Open(id => step = id);
        try
        {
            await db.Database.OpenConnectionAsync(patience);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InvalidCatalogName && target.UpdateAtStart)
        {
            if (await CreateDatabaseAsync(patience) is { } refusal)
            {
                return new DatabaseOutcome(DatabaseState.WrongKind, refusal);
            }

            await db.Database.OpenConnectionAsync(patience);
        }

        var look = await LookAsync(db, isDemo, patience);
        if (look.State != DatabaseState.Old)
        {
            // Nothing to change but the mark of the demo.
            return look.State == DatabaseState.Fits && await DemoDatabase.ProblemAsync(db, isDemo, utcNow, patience) is { } problem
                ? new DatabaseOutcome(DatabaseState.WrongKind, problem)
                : look;
        }

        if (look.IsNewer || !target.UpdateAtStart)
        {
            return look;
        }

        try
        {
            return await UpdateAsync(db, isDemo, utcNow);
        }
        catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.InsufficientPrivilege or PostgresErrorCodes.InvalidSchemaName)
        {
            return new DatabaseOutcome(DatabaseState.Failed, CannotMakeTables);
        }
        catch (Exception ex) when (ex is not NpgsqlException { IsTransient: true })
        {
            var code = ex is PostgresException { SqlState: var state } ? $"SQLSTATE {state}" : ex.GetType().Name;
            return new DatabaseOutcome(
                DatabaseState.Failed,
                $"The database could not be updated: {(step is null ? "it stopped before the first step" : $"the step {step} failed")} ({code}). "
                + "Nothing was changed, the database is exactly as it was before. The version of the app you had before still works with it");
        }
        catch (NpgsqlException ex)
        {
            // The connection was lost, or two programs were in each other's way. All of it was undone, so it can simply be tried again.
            logger.LogWarning("The update of the database was interrupted and undone. It is tried again: {Exception}", Application.Common.Diagnostics.SafeException.Describe(ex));
            return look;
        }
    }

    /// <summary>What there is, without changing anything.</summary>
    private static async Task<DatabaseOutcome> LookAsync(AppDbContext db, bool isDemo, CancellationToken ct)
    {
        var known = db.Database.GetMigrations().ToList();

        // Asked first, because reading a list that isn't there would end the transaction this may be in.
        var hasList = await db.Database.SqlQueryRaw<bool>("SELECT to_regclass('\"__EFMigrationsHistory\"') IS NOT NULL AS \"Value\"").SingleAsync(ct);
        List<string> applied = hasList ? [.. await db.Database.GetAppliedMigrationsAsync(ct)] : [];

        var isOurs = applied.Intersect(known, StringComparer.Ordinal).Any();
        if (!isOurs && (applied.Count > 0 || await db.Database.SqlQueryRaw<bool>(HasOtherTables).SingleAsync(ct)))
        {
            return new DatabaseOutcome(DatabaseState.WrongKind, AnotherProgram);
        }

        var missing = known.Except(applied, StringComparer.Ordinal).ToList();
        var isNewer = applied.Except(known, StringComparer.Ordinal).Any();
        if (missing.Count == 0)
        {
            return new DatabaseOutcome(DatabaseState.Fits, IsNewer: isNewer);
        }

        return await DemoDatabase.ProblemWithOldTablesAsync(db, isDemo, ct) is { } problem
            ? new DatabaseOutcome(DatabaseState.WrongKind, problem)
            : new DatabaseOutcome(DatabaseState.Old, Missing: missing, IsNewer: isNewer);
    }

    private async Task<DatabaseOutcome> UpdateAsync(AppDbContext db, bool isDemo, DateTime utcNow)
    {
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({LockKey})");

        // Again, now that nobody else can change it: another start may have done everything while this one waited.
        var look = await LookAsync(db, isDemo, CancellationToken.None);
        if (look.State != DatabaseState.Old || look.IsNewer)
        {
            return look.State == DatabaseState.Fits && await DemoDatabase.ProblemAsync(db, isDemo, utcNow, CancellationToken.None) is { } wrong
                ? new DatabaseOutcome(DatabaseState.WrongKind, wrong)
                : await DoneAsync(look);
        }

        logger.LogInformation("The database is being updated: {Count} step(s), from {First} on.", look.Missing!.Count, look.Missing[0]);

        // MigrateAsync looks for its list before it makes it, and inside a transaction that failed look would be the end of it.
        await db.Database.ExecuteSqlRawAsync(db.GetService<IHistoryRepository>().GetCreateIfNotExistsScript());
        await db.Database.MigrateAsync();
        if (await DemoDatabase.ProblemAsync(db, isDemo, utcNow, CancellationToken.None) is { } problem)
        {
            return new DatabaseOutcome(DatabaseState.WrongKind, problem); // not committed, so nothing was changed
        }

        await transaction.CommitAsync();
        logger.LogInformation("The database is up to date.");
        return new DatabaseOutcome(DatabaseState.Fits);

        async Task<DatabaseOutcome> DoneAsync(DatabaseOutcome outcome)
        {
            await transaction.CommitAsync(); // at most the mark of the demo
            return outcome;
        }
    }

    /// <summary>Why there is none now; null when it was created. One that somebody else created in the same moment is as good.</summary>
    private async Task<string?> CreateDatabaseAsync(CancellationToken ct)
    {
        var wanted = new NpgsqlConnectionStringBuilder(target.ConnectionString);
        var name = wanted.Database ?? wanted.Username ?? string.Empty;

        // Creating one needs a connection to another. Nearly every server has the first of these, and all have the second.
        foreach (var other in new[] { "postgres", "template1" })
        {
            try
            {
                await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(target.ConnectionString) { Database = other, Pooling = false }.ConnectionString);
                await connection.OpenAsync(ct);
                if (await FindSimilarAsync(connection, name, ct) is { } similar)
                {
                    return SimilarName(similar);
                }

                var quoted = name.Replace("\"", "\"\"", StringComparison.Ordinal);
                await using var create = new NpgsqlCommand($"CREATE DATABASE \"{quoted}\"", connection) { CommandTimeout = CommandSeconds };
                await create.ExecuteNonQueryAsync(CancellationToken.None);
                logger.LogInformation("There was no database with this name. It was created.");
                return null;
            }
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.DuplicateDatabase or PostgresErrorCodes.UniqueViolation)
            {
                return null;
            }
            catch (PostgresException ex) when (ex.SqlState is PostgresErrorCodes.InsufficientPrivilege or PostgresErrorCodes.InvalidCatalogName
                or PostgresErrorCodes.InvalidAuthorizationSpecification or PostgresErrorCodes.InvalidPassword)
            {
                // Not through this one.
            }
        }

        return CannotCreate;
    }

    /// <summary>A database whose name differs only in capital letters; null when there is none, or this user may not see the names.</summary>
    public static async Task<string?> FindSimilarAsync(NpgsqlConnection connection, string name, CancellationToken ct)
    {
        try
        {
            await using var list = new NpgsqlCommand("SELECT datname::text FROM pg_catalog.pg_database ORDER BY datname", connection);
            await using var reader = await list.ExecuteReaderAsync(ct);
            var similar = new List<string>();
            while (await reader.ReadAsync(ct))
            {
                var other = reader.GetString(0);
                if (other == name)
                {
                    return null; // somebody else created it just now
                }

                if (string.Equals(other, name, StringComparison.OrdinalIgnoreCase))
                {
                    similar.Add(other);
                }
            }

            return similar.FirstOrDefault();
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.InsufficientPrivilege)
        {
            return null;
        }
    }

    private AppDbContext Open(Action<string> starts) => new(
        new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(target.ConnectionString, o => o.CommandTimeout(CommandSeconds))

            // The one transaction around all steps is on purpose.
            .ConfigureWarnings(w => w.Ignore(RelationalEventId.MigrationsUserTransactionWarning))
            .LogTo((id, _) => id == RelationalEventId.MigrationApplying, e => starts(((MigrationEventData)e).Migration.GetType().GetCustomAttribute<MigrationAttribute>()!.Id))
            .Options,
        new NoTenant());
}

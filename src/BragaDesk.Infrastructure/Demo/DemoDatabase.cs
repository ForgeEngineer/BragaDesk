using BragaDesk.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Demo;

/// <summary>
/// Keeps the demo and real data apart. The demo works only on a database it marked itself, which it does only when there is no
/// account in it; anything but the demo refuses such a database.
/// </summary>
public static class DemoDatabase
{
    public const string HasRealAccounts =
        "Demo:Enabled is true, but this database has accounts and is not a database of the demo. The demo deletes accounts, so it only works with an empty database of its own";

    public const string BelongsToDemo =
        "This database belongs to the public demo, where every account is deleted, but Demo:Enabled is not true. Use another database, or turn the demo on";

    /// <summary>Null: fine. Else why the app must not work with this database. Marks an empty one for the demo.</summary>
    public static async Task<string?> ProblemAsync(AppDbContext db, bool isDemo, DateTime utcNow, CancellationToken ct)
    {
        if (await db.DemoMarks.AnyAsync(ct))
        {
            return isDemo ? null : BelongsToDemo;
        }

        if (!isDemo)
        {
            return null;
        }

        // While the tables are being made there is a transaction already, and the mark belongs to it.
        await using var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;

        // Nobody adds an account between the look and the mark; a second app that starts now waits here, and then finds the mark.
        await db.Database.ExecuteSqlRawAsync("LOCK TABLE \"Accounts\", \"DemoMarks\" IN SHARE ROW EXCLUSIVE MODE", ct);
        if (await db.DemoMarks.AnyAsync(ct))
        {
            return null;
        }

        if (await db.Accounts.AnyAsync(ct))
        {
            return HasRealAccounts;
        }

        await db.Database.ExecuteSqlAsync($"INSERT INTO \"DemoMarks\" (\"Id\", \"MarkedUtc\") VALUES ({DemoMark.TheOnlyId}, {utcNow})", ct);
        if (transaction is not null)
        {
            await transaction.CommitAsync(ct);
        }

        return null;
    }

    /// <summary>The same question while the tables are older than the app, so with nothing but what is there. Writes nothing.</summary>
    public static async Task<string?> ProblemWithOldTablesAsync(AppDbContext db, bool isDemo, CancellationToken ct)
    {
        async Task<bool> HasRowsAsync(string table)
        {
            var name = $"\"{table}\"";
            return await db.Database.SqlQuery<bool>($"SELECT to_regclass({name}) IS NOT NULL AS \"Value\"").SingleAsync(ct)
                && (table == "DemoMarks"
                    ? await db.Database.SqlQuery<bool>($"SELECT EXISTS (SELECT 1 FROM \"DemoMarks\") AS \"Value\"").SingleAsync(ct)
                    : await db.Database.SqlQuery<bool>($"SELECT EXISTS (SELECT 1 FROM \"Accounts\") AS \"Value\"").SingleAsync(ct));
        }

        return await HasRowsAsync("DemoMarks") ? (isDemo ? null : BelongsToDemo)
            : isDemo && await HasRowsAsync("Accounts") ? HasRealAccounts
            : null;
    }
}

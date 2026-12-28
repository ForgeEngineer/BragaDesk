namespace BragaDesk.Application.Interfaces;

public enum DatabaseState
{
    /// <summary>The tables fit this version, and the database is of the right kind (the demo's, or not).</summary>
    Fits = 1,

    /// <summary>Tables or columns are missing.</summary>
    Old = 2,

    /// <summary>
    /// A database of the demo without the demo, the demo on a database that is not its own, one that holds another program, or
    /// none at all and no right to create it. Nothing may touch it.
    /// </summary>
    WrongKind = 3,

    /// <summary>The database gives no answer: that is another problem, and it has its own message.</summary>
    NoAnswer = 4,

    /// <summary>The tables are old and could not be brought up to date. All of it was undone.</summary>
    Failed = 5,
}

/// <summary>
/// Whether the database is one this app may work with. Before it says yes, it creates a missing database and brings old tables up to
/// date (unless <c>Database__UpdateAtStart</c> is false), and marks an empty one for the demo.
/// </summary>
public interface IDatabaseTables
{
    /// <summary>Asks the database until it fits, then never again.</summary>
    Task<DatabaseState> GetStateAsync(CancellationToken cancellationToken);
}

public static class DatabaseTablesExtensions
{
    /// <summary>For what runs by itself: only on a database that fits. One without an answer fails there with its own message.</summary>
    public static async Task<bool> MustWaitAsync(this IDatabaseTables tables, CancellationToken cancellationToken) =>
        await tables.GetStateAsync(cancellationToken) is DatabaseState.Old or DatabaseState.WrongKind or DatabaseState.Failed;
}

namespace BragaDesk.Application.Interfaces;

public enum DatabaseState
{
    /// <summary>The tables fit this version, and the database is of the right kind (the demo's, or not).</summary>
    Fits = 1,

    /// <summary>Tables or columns are missing.</summary>
    Old = 2,

    /// <summary>A database of the demo without the demo, or the demo on a database that is not its own. Nothing may touch it.</summary>
    WrongKind = 3,

    /// <summary>The database gives no answer: that is another problem, and it has its own message.</summary>
    NoAnswer = 4,
}

/// <summary>
/// Whether the database is one this app may work with. The app never changes the tables itself: a person runs the file with the
/// changes. The one thing it writes is the mark of the demo, into an empty database.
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
        await tables.GetStateAsync(cancellationToken) is DatabaseState.Old or DatabaseState.WrongKind;
}

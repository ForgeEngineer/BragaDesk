namespace BragaDesk.Application.Interfaces;

/// <summary>Whether the tables fit this version of the app. The app never changes them itself: a person runs the file with the changes.</summary>
public interface IDatabaseTables
{
    /// <summary>
    /// True when tables or columns are missing. Asks the database until they are there, then never again. When the database gives
    /// no answer this is false: that is another problem, and it has its own message.
    /// </summary>
    Task<bool> AreOldAsync(CancellationToken cancellationToken);
}

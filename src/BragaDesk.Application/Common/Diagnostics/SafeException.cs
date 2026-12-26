using System.Data.Common;

namespace BragaDesk.Application.Common.Diagnostics;

/// <summary>
/// An exception as it may be written to the log. Exception messages can carry what a user typed, an email address or part of
/// a connection string, so they are never logged (CLAUDE.md §7): only the types, the database's error code and where it
/// happened. Log this instead of passing the exception to the logger.
/// </summary>
public static class SafeException
{
    /// <summary>Type names from the outermost exception inwards, each with its SQLSTATE when it has one, then the stack traces.</summary>
    public static string Describe(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var chain = new List<Exception>();
        for (var ex = exception; ex is not null && chain.Count < 10; ex = ex.InnerException)
        {
            chain.Add(ex);
        }

        var types = string.Join(" <- ", chain.Select(ex =>
            ex is DbException { SqlState: { Length: > 0 } state } ? $"{ex.GetType().FullName} (SQLSTATE {state})" : ex.GetType().FullName));
        var stacks = chain.Select(ex => ex.StackTrace).Where(s => !string.IsNullOrEmpty(s));
        return string.Join(Environment.NewLine, stacks.Prepend(types));
    }
}

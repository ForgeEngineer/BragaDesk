using BragaDesk.Application.Common.Diagnostics;

namespace BragaDesk.API.Hosting;

/// <summary>Remembers where the log files go, so that also a start that fails very early can say why.</summary>
public static class StartProblem
{
    /// <summary>Every sentence that starts like this is ours and holds names of settings only.</summary>
    public const string Refusing = "Refusing to start.";

    // For this start only: the tests start several apps at once, each on a flow of its own.
    private static readonly AsyncLocal<string?> Folder = new();

    public static void GoesTo(string folder) => Folder.Value = folder;

    /// <summary>Always false: the exception goes on as it was, after this wrote it down.</summary>
    public static bool Write(Exception exception)
    {
        if (Folder.Value is { } folder)
        {
            var ours = exception is InvalidOperationException && exception.Message.StartsWith(Refusing, StringComparison.Ordinal);
            FileLog.WriteStartProblem(folder, "BragaDesk did not start." + Environment.NewLine + (ours
                ? exception.Message.Replace("; ", ";" + Environment.NewLine + "  ", StringComparison.Ordinal)
                    + Environment.NewLine + "In web.config, write two underscores where a name here has a colon: Jwt:SigningKey is Jwt__SigningKey."
                : SafeException.Describe(exception)));
        }

        return false;
    }
}

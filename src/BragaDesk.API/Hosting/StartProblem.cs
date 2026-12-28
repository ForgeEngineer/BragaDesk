using BragaDesk.Application.Common.Diagnostics;

namespace BragaDesk.API.Hosting;

/// <summary>Remembers where the log files go, so that also a start that fails very early can say why.</summary>
public static class StartProblem
{
    /// <summary>Every sentence that starts like this is ours and holds names of settings only.</summary>
    public const string Refusing = "Refusing to start.";

    // For this start only: the tests start several apps at once, each on a flow of its own.
    private static readonly AsyncLocal<string?> Folder = new();

    private static readonly AsyncLocal<bool> OnScreen = new();

    public static void GoesTo(string folder) => Folder.Value = folder;

    /// <summary>On a developer's computer: a sentence of ours is shown as it is, without the places in the code.</summary>
    public static void GoesToScreen() => OnScreen.Value = true;

    /// <summary>True when it was shown, and there is nothing more to say.</summary>
    public static bool Show(Exception exception)
    {
        if (!OnScreen.Value || !IsOurs(exception))
        {
            return false;
        }

        Console.Error.WriteLine();
        Console.Error.WriteLine(exception.Message);
        return true;
    }

    private static bool IsOurs(Exception exception) =>
        exception is InvalidOperationException && exception.Message.StartsWith(Refusing, StringComparison.Ordinal);

    /// <summary>Always false: the exception goes on as it was, after this wrote it down.</summary>
    public static bool Write(Exception exception)
    {
        if (Folder.Value is { } folder)
        {
            FileLog.WriteStartProblem(folder, "BragaDesk did not start." + Environment.NewLine + (IsOurs(exception)
                ? exception.Message.Replace("; ", ";" + Environment.NewLine + "  ", StringComparison.Ordinal)
                    + Environment.NewLine + "In web.config, write two underscores where a name here has a colon: Jwt:SigningKey is Jwt__SigningKey."
                : SafeException.Describe(exception)));
        }

        return false;
    }
}

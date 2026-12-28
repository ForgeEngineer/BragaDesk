using System.Globalization;
using BragaDesk.Application.Common.Diagnostics;

namespace BragaDesk.API.Hosting;

/// <summary>
/// The log as files, one for each day, for a server where nothing else can be read: no console, no event log. In a folder next
/// to the app that is never served. Exceptions are written without their messages, like everywhere (CLAUDE.md §7). A folder that
/// can't be written to is no reason to stop: then there are no files.
/// </summary>
public sealed class FileLog(string folder, TimeProvider clock) : ILoggerProvider
{
    public const string FolderName = "logs";
    public const string StartProblemFile = "start-problem.txt";

    private const int KeepDays = 14;
    private const long MaxBytes = 5 * 1024 * 1024;

    private readonly Lock _turn = new();
    private string _today = string.Empty;

    public ILogger CreateLogger(string categoryName) => new Category(this, categoryName);

    public void Dispose()
    {
    }

    /// <summary>Why the app did not start, in a file of its own that is easy to find. Written before there is any log.</summary>
    public static void WriteStartProblem(string folder, string text)
    {
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllText(
                Path.Combine(folder, StartProblemFile),
                $"{DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} UTC{Environment.NewLine}{text}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nowhere to write: the message still goes to the console.
        }
    }

    /// <summary>It started: what was wrong before is not true any more.</summary>
    public static void ForgetStartProblem(string folder)
    {
        try
        {
            File.Delete(Path.Combine(folder, StartProblemFile));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // An old message stays. It has its date in it.
        }
    }

    private void Write(string line)
    {
        lock (_turn)
        {
            try
            {
                var day = clock.GetUtcNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                if (day != _today)
                {
                    Directory.CreateDirectory(folder);
                    foreach (var old in Directory.GetFiles(folder, "log-????-??-??.txt").OrderDescending(StringComparer.Ordinal).Skip(KeepDays))
                    {
                        File.Delete(old);
                    }

                    _today = day;
                }

                var file = new FileInfo(Path.Combine(folder, $"log-{day}.txt"));
                if (!file.Exists || file.Length < MaxBytes)
                {
                    // Shared, because the old and the new program overlap for a moment when a server restarts the app.
                    using var stream = new FileStream(file.FullName, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    using var writer = new StreamWriter(stream);
                    writer.Write(line);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The log must never be what breaks the app.
            }
        }
    }

    private sealed class Category(FileLog log, string name) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information && logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            var time = log.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            var text = formatter(state, null);
            var problem = exception is null ? string.Empty : Environment.NewLine + SafeException.Describe(exception);
            log.Write($"{time} UTC {logLevel} {name}: {text}{problem}{Environment.NewLine}");
        }
    }

    private DateTimeOffset Now => clock.GetUtcNow();
}

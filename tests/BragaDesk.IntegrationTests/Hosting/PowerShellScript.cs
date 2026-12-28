using System.Diagnostics;
using System.Text;
using BragaDesk.IntegrationTests.Import;

namespace BragaDesk.IntegrationTests.Hosting;

/// <summary>Runs PowerShell text in the real Windows PowerShell 5.1, from the root of the repository.</summary>
internal static class PowerShellScript
{
    public static async Task<(int ExitCode, string Output, string Errors)> RunAsync(string text)
    {
        var start = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, WorkingDirectory = ImportFiles.RepositoryRoot };
        foreach (var argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-OutputFormat", "Text", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes("$ProgressPreference = 'SilentlyContinue'\n" + text)) })
        {
            start.ArgumentList.Add(argument);
        }

        // A build started by the script leaves helpers of MSBuild behind, which keep our end of its output open for minutes.
        start.Environment["MSBUILDDISABLENODEREUSE"] = "1";

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw new TimeoutException($"The script did not finish in 120 seconds. Output so far:\n{await output}");
        }

        return (process.ExitCode, await output, await errors);
    }
}

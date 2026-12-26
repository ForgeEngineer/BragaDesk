using System.Diagnostics;
using System.Text;

namespace BragaDesk.UnitTests.Infrastructure;

/// <summary>
/// Which connection string the scripts read from launchSettings.json (tools/lib/common.ps1, used by ef, e2e and backup): the real
/// function in real Windows PowerShell, with made-up text. The project's own file is never read.
/// </summary>
public sealed class ConnectionStringScriptTests
{
    [Theory]
    [InlineData("""{"profiles":{"http":{"environmentVariables":{"ConnectionStrings__DefaultConnection":"new"}}}}""", "new")]
    [InlineData("""{"profiles":{"http":{"environmentVariables":{"ConnectionStrings__Default":"old"}}}}""", "old")]
    [InlineData("""{"profiles":{"http":{"environmentVariables":{"ConnectionStrings__Default":"old","ConnectionStrings__DefaultConnection":"new"}}}}""", "new")]
    [InlineData("""{"profiles":{"a":{"environmentVariables":{"ConnectionStrings__Default":"old"}},"b":{},"c":{"environmentVariables":{"ConnectionStrings__DefaultConnection":"new"}}}}""", "new")]
    [InlineData("""{"profiles":{"http":{"environmentVariables":{"ConnectionStrings__Default":"old","ConnectionStrings__DefaultConnection":""}}}}""", "old")]
    [InlineData("""{"profiles":{"http":{"environmentVariables":{"Other":"x"}}}}""", "ConnectionStrings__DefaultConnection is not set in any profile of launchSettings.json.")]
    public async Task The_new_name_wins_and_the_old_one_still_works(string json, string expected)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "BragaDesk.slnx")))
        {
            root = root.Parent;
        }

        var script = $$"""
            . '{{Path.Combine(root.FullName, "tools", "lib", "common.ps1")}}'
            try { Get-ConnectionString ('{{json}}' | ConvertFrom-Json) } catch { Write-Output $_.Exception.Message }
            """;
        var start = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.Equal(expected, output.Trim());
    }
}

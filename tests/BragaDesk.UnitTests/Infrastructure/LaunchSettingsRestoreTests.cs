using System.Diagnostics;
using System.Text;

namespace BragaDesk.UnitTests.Infrastructure;

/// <summary>
/// The part of tools/dev.ps1 that puts a missing launchSettings.json back: the real function in real Windows PowerShell, in a
/// folder of its own. The project's file and the user's copy are never touched.
/// </summary>
public sealed class LaunchSettingsRestoreTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("bragadesk-launch-");

    private string Target => Path.Combine(_folder.FullName, "Properties", "launchSettings.json");

    private string Copy => Path.Combine(_folder.FullName, "copy.json");

    public void Dispose() => _folder.Delete(recursive: true);

    [Fact]
    public async Task A_missing_file_comes_back_from_the_copy_and_it_says_so()
    {
        await File.WriteAllTextAsync(Copy, "{ \"mine\": \"ñ\" }");

        var (exit, output) = await RunAsync();

        Assert.Equal(0, exit);
        Assert.Contains("put back from your copy", output);
        Assert.Equal(await File.ReadAllBytesAsync(Copy), await File.ReadAllBytesAsync(Target));
    }

    [Fact]
    public async Task An_existing_file_is_never_overwritten_not_even_an_empty_one()
    {
        await File.WriteAllTextAsync(Copy, "copy");
        Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        foreach (var mine in new[] { "my own", string.Empty })
        {
            await File.WriteAllTextAsync(Target, mine);
            var (exit, output) = await RunAsync();
            Assert.Equal((0, string.Empty), (exit, output.Trim()));
            Assert.Equal(mine, await File.ReadAllTextAsync(Target));
        }
    }

    [Fact]
    public async Task With_neither_and_no_database_server_it_explains_what_to_do_and_writes_nothing()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
        await File.WriteAllTextAsync(
            Path.Combine(Path.GetDirectoryName(Target)!, "launchSettings.example.json"),
            """{ "profiles": { "https": { "environmentVariables": { "ConnectionStrings__DefaultConnection": "Host=127.0.0.1;Port=1;Database=d;Username=CHANGE_ME;Password=CHANGE_ME" } } } }""");

        var (exit, output) = await RunAsync();

        Assert.NotEqual(0, exit);
        Assert.Contains("PostgreSQL does not answer", output);
        Assert.False(File.Exists(Target) || File.Exists(Copy));
    }

    private async Task<(int Exit, string Output)> RunAsync()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root!.FullName, "BragaDesk.slnx")))
        {
            root = root.Parent;
        }

        var script = $$"""
            . '{{Path.Combine(root.FullName, "tools", "lib", "common.ps1")}}'
            try { Restore-LaunchSettings -Path '{{Target}}' -Copy '{{Copy}}' } catch { Write-Output $_.Exception.Message; exit 1 }
            """;
        var start = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-EncodedCommand", Convert.ToBase64String(Encoding.Unicode.GetBytes(script)) })
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await process.WaitForExitAsync(timeout.Token);
        return (process.ExitCode, await output);
    }
}

using System.Diagnostics;
using System.Text;

namespace BragaDesk.UnitTests;

/// <summary>
/// The files with which Visual Studio publishes hold the address of a server, and sometimes its password. The real .gitignore
/// and the real tools/public-check.ps1, in a git repository of their own in the temporary folder.
/// </summary>
public sealed class PublicCheckScriptTests : IDisposable
{
    private static readonly string[] Private =
        ["Site.pubxml", "src/App/Properties/PublishProfiles/Site.pubxml", "src/App/Properties/PublishProfiles/Site.pubxml.user", "docs/deep/er/My Site.PublishSettings", "site.publishsettings"];

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("bragadesk-public-");

    public PublicCheckScriptTests()
    {
        File.Copy(Path.Combine(TestPaths.Root, ".gitignore"), Path.Combine(_folder.FullName, ".gitignore"));
        foreach (var file in Private.Append("readme.txt"))
        {
            var path = Path.Combine(_folder.FullName, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "nothing to see");
        }

        Git("init", "--quiet");
    }

    public void Dispose()
    {
        // git makes its own files read-only.
        foreach (var file in _folder.EnumerateFiles("*", SearchOption.AllDirectories))
        {
            file.Attributes = FileAttributes.Normal;
        }

        _folder.Delete(recursive: true);
    }

    [Fact]
    public void Publish_files_are_ignored_in_every_folder_and_the_check_fails_when_one_is_tracked()
    {
        Git("add", "--all");
        Assert.Equal([".gitignore", "readme.txt"], Git("ls-files").Split('\n', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal));
        var (exit, output) = Check();
        Assert.True(exit == 0, output);
        Assert.Contains("PASS     Files that must never be in git", output);

        foreach (var file in Private)
        {
            Git("add", "--force", file);
            (exit, output) = Check();
            Assert.True(exit == 1, $"{file}: {output}");
            Assert.Contains("FOUND    Files that must never be in git (1)", output);
            Assert.Contains(file, output);

            // Deleted here, but not in git: it is still published.
            var path = Path.Combine(_folder.FullName, file);
            File.Move(path, path + ".away.txt");
            Assert.Equal(1, Check().Exit);
            File.Move(path + ".away.txt", path);
            Git("rm", "--cached", "--quiet", file);
        }
    }

    private (int Exit, string Output) Check() =>
        Run("powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(TestPaths.Root, "tools", "public-check.ps1"), "-Root", _folder.FullName);

    private string Git(params string[] arguments)
    {
        var (exit, output) = Run("git", ["-C", _folder.FullName, "-c", "core.autocrlf=false", .. arguments]);
        return exit == 0 ? output : throw new InvalidOperationException($"git {arguments[0]} failed: {output}");
    }

    private static (int Exit, string Output) Run(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, CreateNoWindow = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output);
    }
}

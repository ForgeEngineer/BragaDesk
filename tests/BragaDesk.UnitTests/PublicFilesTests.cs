using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace BragaDesk.UnitTests;

/// <summary>The repository is public: what must be in it, and the name that must never come back (tools/public-check.ps1 checks more).</summary>
public class PublicFilesTests
{
    private const string Notice = "Required Notice: Copyright 2026 Luis Bragagnolo (https://github.com/ForgeEngineer)";

    // In two parts, so that this file does not find itself.
    private static readonly Regex FormerName = new(@"braga[\W_]*" + "systems", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    [Fact]
    public void The_former_company_name_is_nowhere()
    {
        var files = PublishedFiles();
        Assert.True(files.Count > 300, $"Only {files.Count} files were found: the check does not look where it should.");

        var found = files.AsParallel().Where(f => FormerName.IsMatch(f) || Texts(Path.Combine(TestPaths.Root, f)).Any(FormerName.IsMatch)).Order();

        Assert.Empty(found);
    }

    [Theory]
    [InlineData("Braga#", true)]
    [InlineData("braga #", true)]
    [InlineData("braga-#.example", true)]
    [InlineData("BragaDesk by Luis Bragagnolo", false)]
    public void The_former_name_is_known_in_every_spelling(string text, bool expected) =>
        Assert.Equal(expected, FormerName.IsMatch(text.Replace("#", "Systems")));

    [Fact]
    public void The_license_and_the_app_carry_the_same_notice()
    {
        Assert.Contains($"\n{Notice}", Read("LICENSE.md").ReplaceLineEndings("\n"));
        Assert.StartsWith("# PolyForm Shield License 1.0.0", Read("LICENSE.md"));
        Assert.Contains($"'{Notice}'", Read("src/BragaDesk.PWA/src/app/app-info.ts"));
        Assert.Contains(Notice, Read("README.md"));
    }

    [Fact]
    public void The_version_is_the_same_everywhere()
    {
        var version = Regex.Match(Read("src/BragaDesk.PWA/src/app/app-info.ts"), "APP_VERSION = '([^']+)'").Groups[1].Value;

        Assert.NotEmpty(version);
        Assert.Contains($"<Version>{version}</Version>", Read("Directory.Build.props"));
        Assert.Contains($"\"version\": \"{version}\"", Read("src/BragaDesk.PWA/package.json"));
    }

    private static string Read(string file) => File.ReadAllText(Path.Combine(TestPaths.Root, file));

    /// <summary>What git tracks, and what is new and not ignored. Without git (a ZIP file), every file that is not built or downloaded.</summary>
    private static List<string> PublishedFiles()
    {
        if (!Path.Exists(Path.Combine(TestPaths.Root, ".git")))
        {
            return Directory.EnumerateFiles(TestPaths.Root, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(TestPaths.Root, f).Replace('\\', '/'))
                .Where(f => !Regex.IsMatch(f, @"(^|/)(bin|obj|node_modules|dist|\.angular|\.vs)/"))
                .ToList();
        }

        using var git = Process.Start(new ProcessStartInfo("git", "-c core.quotePath=false ls-files --cached --others --exclude-standard")
        {
            WorkingDirectory = TestPaths.Root, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8, CreateNoWindow = true,
        })!;
        var files = git.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        git.WaitForExit();
        return files.Distinct().Where(f => File.Exists(Path.Combine(TestPaths.Root, f))).ToList();
    }

    private static IEnumerable<string> Texts(string path)
    {
        if (!path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            // Latin-1 also finds plain letters inside a picture.
            yield return path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? File.ReadAllText(path, Encoding.Latin1) : File.ReadAllText(path);
            yield break;
        }

        using var zip = ZipFile.OpenRead(path);
        foreach (var part in zip.Entries)
        {
            using var reader = new StreamReader(part.Open());
            yield return reader.ReadToEnd();
        }
    }
}

using System.Diagnostics;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace BragaDesk.ArchitectureTests;

/// <summary>The made-up AI and any other development fake exist in Debug builds only.</summary>
public sealed class ReleaseBuildTests
{
    [Fact]
    public async Task A_release_build_contains_no_development_fake()
    {
#if DEBUG
        // Guards the check below against a renamed namespace: the fakes are really there in Debug.
        Assert.Contains(Types(Layers.Infrastructure.Location), IsFake);
#endif
        var root = Root();
        var output = Path.Combine(Path.GetTempPath(), $"bd-release-{Guid.NewGuid():N}");
        try
        {
            // Its own folder, so it never disturbs another build of the same projects.
            var start = new ProcessStartInfo("dotnet")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                ArgumentList = { "build", Path.Combine(root, "src", "BragaDesk.API"), "-c", "Release", "--artifacts-path", output, "--nologo", "-v", "q", "-nodeReuse:false" },
            };
            using var build = Process.Start(start)!;
            var text = build.StandardOutput.ReadToEndAsync();
            var errors = build.StandardError.ReadToEndAsync();
            await build.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(5));
            Assert.True(build.ExitCode == 0, $"{await text}{await errors}");

            var folder = Path.Combine(output, "bin", "BragaDesk.API", "release");
            foreach (var file in new[] { "BragaDesk.API.dll", "BragaDesk.Infrastructure.dll", "BragaDesk.Application.dll", "BragaDesk.Domain.dll" })
            {
                Assert.DoesNotContain(Types(Path.Combine(folder, file)), IsFake);
            }
        }
        finally
        {
            Directory.Delete(output, recursive: true);
        }
    }

    private static bool IsFake(string type) => type.Contains(".DevFakes.", StringComparison.Ordinal) || type.Contains(".Fake", StringComparison.Ordinal);

    private static List<string> Types(string path)
    {
        using var stream = File.OpenRead(path);
        using var file = new PEReader(stream);
        var reader = file.GetMetadataReader();
        return reader.TypeDefinitions.Select(reader.GetTypeDefinition).Select(t => $"{reader.GetString(t.Namespace)}.{reader.GetString(t.Name)}").ToList();
    }

    private static string Root()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "BragaDesk.slnx")))
        {
            folder = folder.Parent;
        }

        return folder?.FullName ?? throw new InvalidOperationException("The repository was not found.");
    }
}

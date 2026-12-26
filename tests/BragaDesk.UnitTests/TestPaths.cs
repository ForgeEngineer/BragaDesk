namespace BragaDesk.UnitTests;

internal static class TestPaths
{
    /// <summary>The folder of the repository.</summary>
    public static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(folder!.FullName, "BragaDesk.slnx")))
        {
            folder = folder.Parent;
        }

        return folder.FullName;
    }
}

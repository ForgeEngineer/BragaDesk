namespace BragaDesk.Application.Features.Import;

/// <summary>The one place for the import's limits.</summary>
public static class ImportLimits
{
    public const int MaxFileMegabytes = 5;
    public const int MaxFileBytes = MaxFileMegabytes * 1024 * 1024;

    /// <summary>Data rows (the header and blank rows don't count).</summary>
    public const int MaxRows = 2000;
}

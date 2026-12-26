namespace BragaDesk.API.Options;

/// <summary>Bound from <c>DataProtection</c>: where the keys live that encrypt mailbox passwords.</summary>
public sealed class MailKeysOptions
{
    public const string SectionName = "DataProtection";

    /// <summary>A full path outside the repository. Without the files in it, every saved password must be typed again.</summary>
    public string? KeysPath { get; set; }

    public bool IsSet => !string.IsNullOrWhiteSpace(KeysPath) && !KeysPath.Contains("CHANGE_ME", StringComparison.OrdinalIgnoreCase);

    /// <summary>Why the folder can't be used, or null. The keys must never end up in git.</summary>
    public string? Problem()
    {
        if (!IsSet)
        {
            return null;
        }

        if (!Path.IsPathFullyQualified(KeysPath!))
        {
            return "must be a full path";
        }

        for (var folder = new DirectoryInfo(Path.GetFullPath(KeysPath!)); folder is not null; folder = folder.Parent)
        {
            if (Path.Exists(Path.Combine(folder.FullName, ".git")))
            {
                return "must be outside the repository";
            }
        }

        return null;
    }
}

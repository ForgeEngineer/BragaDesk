using System.Globalization;
using System.Text;
using BragaDesk.API.Options;

namespace BragaDesk.API.Hosting;

/// <summary>
/// What is wrong with the settings before the app starts. Says the name of a setting and what to do, never its value: the
/// answer goes into a file.
/// </summary>
public static class StartupSettings
{
    public const string PlaceholderMarker = "CHANGE_ME";

    /// <summary>Random text has many different characters; "aaaaaaaa…" and "passwordpassword…" don't.</summary>
    private const int MinDifferentCharacters = 12;

    private static readonly string[] Numbers =
    [
        "Jwt:AccessTokenMinutes", "Auth:RefreshTokenDays", "Anthropic:TimeoutSeconds", "Database:MaxConnections",
        "RateLimiting:CredentialsPermitLimit", "RateLimiting:RefreshPermitLimit", "RateLimiting:AiPermitLimit",
        "RateLimiting:MailPermitLimit", "RateLimiting:WindowSeconds", "Demo:MaxAccounts", "Demo:LookAroundPerHour", "Demo:RegisterPerHour",
    ];

    private static readonly string[] Switches = ["Auth:AllowRegistration", "Dev:FakeAi", "Dev:FakeMail", "Demo:Enabled", "Database:UpdateAtStart"];

    public static bool IsMissing(string? value) =>
        string.IsNullOrWhiteSpace(value) || value.Contains(PlaceholderMarker, StringComparison.OrdinalIgnoreCase);

    /// <summary>What every place but a developer's computer needs.</summary>
    public static List<string> Problems(IConfiguration config)
    {
        // The demo has no mailbox passwords, so it needs no keys for them.
        string[] keys = bool.TryParse(config["Demo:Enabled"], out var isDemo) && isDemo ? [] : ["DataProtection:KeysPath"];
        string[] required = ["Jwt:Issuer", "Jwt:Audience", "Jwt:SigningKey", "Client:Origin", .. keys];
        var problems = required.Where(key => IsMissing(config[key])).Select(key => $"{key} is missing or a placeholder").ToList();

        var signingKey = config["Jwt:SigningKey"];
        if (!string.IsNullOrEmpty(signingKey) && Encoding.UTF8.GetByteCount(signingKey) < JwtOptions.MinSigningKeyBytes)
        {
            problems.Add($"Jwt:SigningKey must be at least {JwtOptions.MinSigningKeyBytes} bytes");
        }

        var origin = config["Client:Origin"];
        if (!string.IsNullOrEmpty(origin) && !Uri.TryCreate(origin, UriKind.Absolute, out _))
        {
            problems.Add("Client:Origin must be an absolute URL");
        }

        return problems;
    }

    /// <summary>What a server that everybody can reach needs besides that.</summary>
    public static List<string> ServerProblems(IConfiguration config, string webRoot)
    {
        var problems = new List<string>();

        // Any setting, also one that is not required: whoever left the mark meant to come back to it.
        problems.AddRange(config.AsEnumerable()
            .Where(s => s.Value?.Contains(PlaceholderMarker, StringComparison.OrdinalIgnoreCase) == true)
            .Select(s => $"{s.Key} is missing or a placeholder"));

        var signingKey = config["Jwt:SigningKey"];
        if (!IsMissing(signingKey) && Encoding.UTF8.GetByteCount(signingKey!) >= JwtOptions.MinSigningKeyBytes && signingKey!.Distinct().Count() < MinDifferentCharacters)
        {
            problems.Add("Jwt:SigningKey is too easy to guess: use a long random text");
        }

        if (Uri.TryCreate(config["Client:Origin"], UriKind.Absolute, out var origin)
            && (origin.Scheme != Uri.UriSchemeHttps || origin.AbsolutePath != "/" || origin.Query.Length > 0 || origin.Fragment.Length > 0 || origin.UserInfo.Length > 0))
        {
            problems.Add("Client:Origin must be the address people open, with https:// and nothing after the name");
        }

        if (config["DataProtection:KeysPath"] is { } keys && !IsMissing(keys) && Path.IsPathFullyQualified(keys) && IsInside(keys, webRoot))
        {
            problems.Add("DataProtection:KeysPath must not be inside wwwroot, where everybody could download the keys");
        }

        if (!ProxyOptions.TryParse(config["Proxy:Networks"], out _))
        {
            problems.Add("Proxy:Networks must be address ranges such as 192.0.2.0/24, separated by commas");
        }

        problems.AddRange(Numbers
            .Where(key => !string.IsNullOrEmpty(config[key]) && !(int.TryParse(config[key], NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0))
            .Select(key => $"{key} must be a whole number above 0"));
        problems.AddRange(Switches.Where(key => !string.IsNullOrEmpty(config[key]) && !bool.TryParse(config[key], out _)).Select(key => $"{key} must be true or false"));
        return problems;
    }

    private static bool IsInside(string path, string folder)
    {
        var (inner, outer) = (Path.GetFullPath(path), Path.GetFullPath(folder));
        return (Path.TrimEndingDirectorySeparator(inner) + Path.DirectorySeparatorChar)
            .StartsWith(Path.TrimEndingDirectorySeparator(outer) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}

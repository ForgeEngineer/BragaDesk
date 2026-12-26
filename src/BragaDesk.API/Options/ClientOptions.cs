namespace BragaDesk.API.Options;

/// <summary>
/// The PWA. Bound from the <c>Client</c> section (env var <c>Client__Origin</c>, e.g. <c>https://localhost:4200</c>).
/// Used for CORS and for the Origin check on the refresh and logout endpoints.
/// </summary>
public sealed class ClientOptions
{
    public const string SectionName = "Client";

    /// <summary>Scheme, host and port only; no path, no trailing slash needed.</summary>
    public string Origin { get; set; } = string.Empty;

    /// <summary>True when <paramref name="origin"/> (an Origin request header) is the configured client.</summary>
    public bool IsClientOrigin(string? origin) =>
        !string.IsNullOrWhiteSpace(Origin)
        && !string.IsNullOrWhiteSpace(origin)
        && string.Equals(Origin.TrimEnd('/'), origin.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
}

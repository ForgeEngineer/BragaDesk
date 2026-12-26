namespace BragaDesk.Domain.Common;

/// <summary>Links the app stores to be opened later. Only web addresses: never javascript:, file:, data: and the like.</summary>
public static class WebLink
{
    /// <summary>True for an absolute http or https URL with a host and no spaces or control characters in it.</summary>
    public static bool IsHttpUrl(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && !value.Trim().Any(c => char.IsWhiteSpace(c) || char.IsControl(c))
        && Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && uri.Host.Length > 0;
}

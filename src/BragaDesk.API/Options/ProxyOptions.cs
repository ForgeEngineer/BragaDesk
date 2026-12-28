using System.Net;

namespace BragaDesk.API.Options;

/// <summary>
/// The proxy in front of the app, if there is one. Bound from <c>Proxy</c>. Its headers are believed only when the connection
/// really comes from <see cref="Networks"/>; without that setting they are ignored.
/// </summary>
public sealed class ProxyOptions
{
    public const string SectionName = "Proxy";

    /// <summary>The proxy's address ranges, such as <c>192.0.2.0/24</c>, separated by commas or spaces. Empty: there is no proxy.</summary>
    public string? Networks { get; set; }

    /// <summary>Where the proxy writes the visitor's address: one address, set by the proxy itself on every request.</summary>
    public string AddressHeader { get; set; } = "CF-Connecting-IP";

    /// <summary>The ranges; false when one of them can't be read.</summary>
    public static bool TryParse(string? text, out IReadOnlyList<IPNetwork> networks)
    {
        var found = new List<IPNetwork>();
        networks = found;
        foreach (var part in (text ?? string.Empty).Split([',', ';', ' ', '\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries))
        {
            // A range that covers everybody would believe everybody.
            if (!IPNetwork.TryParse(part, out var network) || network.PrefixLength == 0)
            {
                return false;
            }

            found.Add(network);
        }

        return true;
    }
}

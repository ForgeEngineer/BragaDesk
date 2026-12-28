using System.Net;
using BragaDesk.API.Options;
using Microsoft.Extensions.Options;

namespace BragaDesk.API.Hosting;

/// <summary>
/// Behind a proxy every connection comes from the proxy. When, and only when, it comes from the configured ranges, the visitor's
/// address and scheme are taken from its headers. From anybody else those headers are worth nothing: everybody can write them.
/// </summary>
public sealed class VisitorAddress(RequestDelegate next, IOptions<ProxyOptions> options, ILogger<VisitorAddress> logger)
{
    public const string SchemeHeader = "X-Forwarded-Proto";

    private readonly IReadOnlyList<IPNetwork> _proxies =
        ProxyOptions.TryParse(options.Value.Networks, out var networks) ? networks : throw new InvalidOperationException("Proxy:Networks can't be read.");

    private int _warned;

    public Task InvokeAsync(HttpContext context)
    {
        var connection = context.Connection;
        connection.RemoteIpAddress = Plain(connection.RemoteIpAddress);
        var headers = context.Request.Headers;
        var written = headers[options.Value.AddressHeader];

        // No address of the connection means no proof of who it is, so nothing is believed then either.
        if (connection.RemoteIpAddress is { } sender && _proxies.Any(p => p.Contains(sender)))
        {
            if (written.Count == 1 && IPAddress.TryParse(written[0], out var visitor))
            {
                connection.RemoteIpAddress = Plain(visitor);
            }

            if (headers[SchemeHeader] is [{ } scheme] && (scheme == Uri.UriSchemeHttps || scheme == Uri.UriSchemeHttp))
            {
                context.Request.Scheme = scheme;
            }
        }
        else if (written.Count > 0 && Interlocked.Exchange(ref _warned, 1) == 0)
        {
            // Once: either somebody plays with headers, or the proxy is missing from the setting and all visitors share one limit.
            logger.LogWarning(
                "A request had the header {Header}, but came from {Sender}, which is not in Proxy:Networks. The header was ignored. If that is your proxy, add its range.",
                options.Value.AddressHeader, connection.RemoteIpAddress);
        }

        return next(context);
    }

    /// <summary>Who the limits count: an address, or for IPv6 its first half, because one connection there has all of the rest.</summary>
    public static string LimitKey(IPAddress? address)
    {
        if (address is null)
        {
            return "unknown";
        }

        address = Plain(address)!;
        return address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
            ? Convert.ToHexString(address.GetAddressBytes().AsSpan(0, 8))
            : address.ToString();
    }

    private static IPAddress? Plain(IPAddress? address) => address is { IsIPv4MappedToIPv6: true } ? address.MapToIPv4() : address;
}

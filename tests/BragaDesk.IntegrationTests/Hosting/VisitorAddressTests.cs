using System.Net;
using BragaDesk.IntegrationTests.Auth;

namespace BragaDesk.IntegrationTests.Hosting;

/// <summary>The limits count the real visitor, and nobody can write themselves another address to escape them.</summary>
public sealed class VisitorAddressTests
{
    private const string Header = "CF-Connecting-IP";
    private const string Proxy = "192.0.2.10";
    private const string Visitor = "198.51.100.7";
    private static readonly (string, string)[] Behind = [("Proxy:Networks", "192.0.2.0/24, 2001:db8:1::/48"), ("RateLimiting:CredentialsPermitLimit", "2")];

    [Fact]
    public async Task Behind_the_proxy_every_visitor_has_a_limit_of_their_own()
    {
        using var server = new Server(Behind);
        var client = server.Https();

        Assert.Equal([401, 401, 429], await TryAsync(client, 3, _ => (Proxy, Visitor)));

        // Another visitor, through another address of the same proxy, and one through its IPv6 range.
        Assert.Equal([401, 401, 429], await TryAsync(client, 3, i => ($"192.0.2.{i + 20}", "198.51.100.8")));
        Assert.Equal([401, 401, 429], await TryAsync(client, 3, _ => ("2001:db8:1::5", "198.51.100.9")));

        // The first one again, whatever address of the proxy it comes through.
        Assert.Equal([429], await TryAsync(client, 1, _ => ("192.0.2.99", Visitor)));
    }

    [Fact]
    public async Task Whoever_does_not_come_from_the_proxy_can_not_choose_an_address()
    {
        using var server = new Server(Behind);
        var client = server.Https();

        // Each time another made-up address in the header. What counts is where the request comes from.
        Assert.Equal([401, 401, 429, 429], await TryAsync(client, 4, i => ("203.0.113.5", $"198.51.100.{i + 50}")));

        // And nobody can use up the limit of somebody else that way.
        Assert.Equal([401], await TryAsync(client, 1, _ => (Proxy, "198.51.100.50")));
        Assert.Contains("not in Proxy:Networks", server.Log());
    }

    [Fact]
    public async Task Without_the_setting_the_header_means_nothing()
    {
        using var server = new Server(("RateLimiting:CredentialsPermitLimit", "2"));

        Assert.Equal([401, 401, 429, 429], await TryAsync(server.Https(), 4, i => (Proxy, $"198.51.100.{i + 1}")));
        Assert.Contains("Proxy:Networks is not set", server.Log());
    }

    [Fact]
    public async Task Without_an_address_of_the_connection_nothing_is_believed()
    {
        using var server = new Server(Behind);

        Assert.Equal([401, 401, 429], await TryAsync(server.Https(), 3, i => (null, $"198.51.100.{i + 1}")));
    }

    [Theory]
    [InlineData("X-Forwarded-For", "198.51.100.{0}")] // visitors can write into it, and the proxy only adds to it
    [InlineData("X-Real-IP", "198.51.100.{0}")]
    [InlineData("True-Client-IP", "198.51.100.{0}")]
    [InlineData(Header, "198.51.100.{0}, 198.51.100.9")]
    [InlineData(Header, "not an address {0}")]
    public async Task Even_from_the_proxy_only_one_clear_address_in_the_one_header_counts(string header, string value)
    {
        using var server = new Server(Behind);
        var client = server.Https();

        var statuses = new List<int>();
        for (var i = 1; i <= 3; i++)
        {
            statuses.Add(await SignInAsync(client, Proxy, header, string.Format(System.Globalization.CultureInfo.InvariantCulture, value, i)));
        }

        Assert.Equal([401, 401, 429], statuses);
    }

    [Fact]
    public async Task One_connection_with_many_IPv6_addresses_is_one_visitor()
    {
        using var server = new Server(Behind);
        var client = server.Https();

        Assert.Equal([401, 401, 429], await TryAsync(client, 3, i => (Proxy, $"2001:db8:aaaa:1:{i + 1}::{i + 7}")));
        Assert.Equal([401], await TryAsync(client, 1, _ => (Proxy, "2001:db8:aaaa:2::1")));

        // The same visitor, written as IPv4 and as IPv4 inside IPv6.
        Assert.Equal([401, 401, 429], await TryAsync(client, 3, i => (Proxy, i % 2 == 0 ? "203.0.113.77" : "::ffff:203.0.113.77")));
    }

    private static async Task<List<int>> TryAsync(HttpClient client, int times, Func<int, (string? Sender, string Visitor)> from)
    {
        var statuses = new List<int>();
        for (var i = 0; i < times; i++)
        {
            var (sender, visitor) = from(i);
            statuses.Add(await SignInAsync(client, sender, Header, visitor));
        }

        return statuses;
    }

    private static async Task<int> SignInAsync(HttpClient client, string? sender, string header, string value)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/login") { Content = JsonContent.Create(new { email = "nobody@x.example", password = AuthHttp.StrongPassword }) };
        if (sender is not null)
        {
            request.Headers.Add(BragaDeskApiFactory.SenderHeader, sender);
        }

        request.Headers.TryAddWithoutValidation(header, value);
        return (int)(await client.SendAsync(request)).StatusCode;
    }
}

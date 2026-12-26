using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace BragaDesk.IntegrationTests;

public sealed class HealthEndpointTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    [Fact]
    public async Task Health_is_anonymous_and_returns_200_when_the_database_is_reachable()
    {
        var response = await factory.CreateClient().GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("healthy", body.GetProperty("status").GetString());
        Assert.Equal("up", body.GetProperty("database").GetString());
    }
}

using System.Net;
using BragaDesk.IntegrationTests.Postgres;

namespace BragaDesk.IntegrationTests;

/// <summary>The setting is ConnectionStrings__DefaultConnection; a settings file with the older name works unchanged.</summary>
public sealed class ConnectionStringNameTests
{
    private const string Nowhere = "Host=localhost;Port=1;Database=bd_test_none;Username=nobody;Password=none;Timeout=2";

    [Fact]
    public async Task The_old_name_works_when_the_new_one_is_missing()
    {
        await using var factory = new BragaDeskApiFactory();
        factory.Settings["ConnectionStrings:DefaultConnection"] = string.Empty;
        factory.Settings["ConnectionStrings:Default"] = TestDatabase.ConnectionString;

        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().GetAsync("/health")).StatusCode);
    }

    [Fact]
    public async Task With_both_the_new_name_wins()
    {
        await using var factory = new BragaDeskApiFactory();
        factory.Settings["ConnectionStrings:Default"] = Nowhere;

        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().GetAsync("/health")).StatusCode);
    }

    [Fact]
    public async Task With_neither_it_refuses_to_start_and_names_the_new_one()
    {
        await using var factory = new BragaDeskApiFactory();
        factory.Settings["ConnectionStrings:DefaultConnection"] = string.Empty;

        var problem = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());

        Assert.Contains("ConnectionStrings:DefaultConnection is missing", problem.Message);
    }
}

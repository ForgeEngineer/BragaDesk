using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Identity;

namespace BragaDesk.IntegrationTests;

/// <summary>GET /api/v1/companies through real HTTP, so authentication and authorization run.</summary>
public sealed class CompaniesEndpointTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    private const string Url = "/api/v1/companies";

    [Fact]
    public async Task Returns_only_the_callers_account_rows()
    {
        var (mine, theirs) = (Account.Create("Mine"), Account.Create("Theirs"));
        await factory.SeedAsync(
            mine, theirs,
            Company.Create(mine.Id, "Alpha Roofing"),
            Company.Create(mine.Id, "Beta Bakery"),
            Company.Create(theirs.Id, "Gamma Garage"));

        var page = await GetPageAsync(await ClientAsync(mine.Id), Url);

        Assert.Equal(2, page.TotalCount);
        Assert.Equal(["Alpha Roofing", "Beta Bakery"], page.Items.Select(c => c.Name));
    }

    [Fact]
    public async Task Status_and_source_are_sent_as_integers()
    {
        var account = Account.Create("Owner");
        await factory.SeedAsync(account, Company.Create(account.Id, "Acme", RelationshipStatus.Customer, Source.Referral));

        var response = await (await ClientAsync(account.Id)).GetAsync(Url);

        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        var item = json.GetProperty("items")[0];
        Assert.Equal(JsonValueKind.Number, item.GetProperty("status").ValueKind);
        Assert.Equal((int)RelationshipStatus.Customer, item.GetProperty("status").GetInt32());
        Assert.Equal((int)Source.Referral, item.GetProperty("source").GetInt32());
    }

    [Fact]
    public async Task Token_without_accountId_gets_zero_rows()
    {
        var other = Account.Create("Other");
        await factory.SeedAsync(other, Company.Create(other.Id, "Should Not Leak"));

        var page = await GetPageAsync(await ClientAsync(accountId: null), Url);

        Assert.Equal(0, page.TotalCount);
        Assert.Empty(page.Items);
    }

    [Fact]
    public async Task No_token_returns_401()
    {
        var response = await factory.CreateClient().GetAsync(Url);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Token_signed_with_another_key_returns_401()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", TestTokens.For(Guid.CreateVersion7(), Guid.CreateVersion7(), "a-different-key-that-is-also-long-enough-0123456789"));

        var response = await client.GetAsync(Url);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Soft_deleted_companies_are_hidden()
    {
        var account = Account.Create("Owner");
        var deleted = Company.Create(account.Id, "Gone Gutters");
        deleted.MarkDeleted(DateTime.UtcNow);
        await factory.SeedAsync(account, Company.Create(account.Id, "Kept Kitchens"), deleted);

        var page = await GetPageAsync(await ClientAsync(account.Id), Url);

        Assert.Equal(["Kept Kitchens"], page.Items.Select(c => c.Name));
    }

    [Fact]
    public async Task Search_paging_and_sorting_apply()
    {
        var account = Account.Create("Owner");
        await factory.SeedAsync(
            account,
            Company.Create(account.Id, "Acme North"),
            Company.Create(account.Id, "Acme South"),
            Company.Create(account.Id, "Acme East"),
            Company.Create(account.Id, "Zenith"));

        var page = await GetPageAsync(
            await ClientAsync(account.Id), $"{Url}?search=acme&page=1&pageSize=2&sortBy=name&sortDescending=true");

        Assert.Equal(3, page.TotalCount);
        Assert.Equal(2, page.PageSize);
        Assert.Equal(["Acme South", "Acme North"], page.Items.Select(c => c.Name));
    }

    [Fact]
    public async Task PageSize_above_100_is_clamped()
    {
        var account = Account.Create("Owner");
        await factory.SeedAsync(account);

        var page = await GetPageAsync(await ClientAsync(account.Id), $"{Url}?pageSize=500");

        Assert.Equal(100, page.PageSize);
    }

    [Fact]
    public async Task Unknown_sort_field_returns_422_with_a_stable_code()
    {
        var account = Account.Create("Owner");
        await factory.SeedAsync(account);

        var response = await (await ClientAsync(account.Id)).GetAsync($"{Url}?sortBy=password");

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("validation_failed", problem.GetProperty("code").GetString());
        Assert.True(problem.GetProperty("errors").TryGetProperty("sortBy", out _));
    }

    [Fact]
    public async Task Account_without_the_customer_module_gets_404()
    {
        var account = Account.Create("Suppliers only", AccountModules.SupplierManagement);
        await factory.SeedAsync(account, Company.Create(account.Id, "Hidden"));

        var response = await (await ClientAsync(account.Id)).GetAsync(Url);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("not_found", problem.GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("/api/v1/people")]
    [InlineData("/api/v1/deals")]
    [InlineData("/api/v1/activities")]
    [InlineData("/api/v1/tasks")]
    [InlineData("/api/v1/account/settings")]
    public async Task Every_crm_endpoint_is_404_without_the_customer_module(string url)
    {
        var account = Account.Create("Suppliers only", AccountModules.SupplierManagement);
        await factory.SeedAsync(account);

        var get = await (await ClientAsync(account.Id)).GetAsync(url);
        Assert.Equal(HttpStatusCode.NotFound, get.StatusCode);

        if (url != "/api/v1/account/settings")
        {
            var post = await (await ClientAsync(account.Id)).PostAsJsonAsync(url, new { name = "x", title = "x" });
            Assert.Equal(HttpStatusCode.NotFound, post.StatusCode);
        }
    }

    /// <summary>A real user of the account. Without one: a user whose token names no account at all.</summary>
    private async Task<HttpClient> ClientAsync(Guid? accountId)
    {
        if (accountId is not { } home)
        {
            var nowhere = Account.Create("Not in the token");
            await factory.SeedAsync(nowhere);
            home = nowhere.Id;
        }

        var user = AppUser.Create(home, Auth.AuthHttp.NewEmail(), "Owner", DateTime.UtcNow);
        await factory.SeedAsync(user);
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestTokens.For(user.Id, accountId));
        return client;
    }

    private static async Task<PagedResult<CompanyDto>> GetPageAsync(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<PagedResult<CompanyDto>>())!;
    }
}

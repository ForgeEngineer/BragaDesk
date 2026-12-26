using System.Net;
using System.Net.Http.Json;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Deals;
using BragaDesk.Application.Features.People;
using BragaDesk.Application.Features.Tasks;
using BragaDesk.Domain.Enums;
using BragaDesk.IntegrationTests.Crm;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.IntegrationTests.Postgres;

/// <summary>
/// Behaviour that depends on PostgreSQL itself: the raw jsonb tag filter, decimal ordering, ILIKE search, and the
/// exact round-trip of jsonb, date, numeric and timestamptz values. Each test signs up its own accounts.
/// </summary>
public sealed class PostgresBehaviourTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    [Fact]
    public async Task Tag_filter_returns_only_the_callers_companies_and_people_with_that_tag()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var other = await CrmApi.SignUpAsync(factory);

        var roofer = await api.CreateCompanyAsync("Roofer");
        var bakery = await api.CreateCompanyAsync("Bakery");
        await api.CreateCompanyAsync("Untagged");
        await SetTagsAsync(api, "companies", roofer.Id, "Roofing", "Juniper County");
        await SetTagsAsync(api, "companies", bakery.Id, "juniper county");

        var theirs = await other.CreateCompanyAsync("Their Roofer");
        await SetTagsAsync(other, "companies", theirs.Id, "roofing", "juniper county");

        var mike = await api.CreatePersonAsync("Mike", roofer.Id);
        await api.CreatePersonAsync("Ana");
        await SetTagsAsync(api, "people", mike.Id, "VIP");
        var theirPerson = await other.CreatePersonAsync("Their VIP");
        await SetTagsAsync(other, "people", theirPerson.Id, "vip");

        Assert.Equal(["Roofer"], await CompanyNamesAsync(api, "tag=roofing"));
        Assert.Equal(["Bakery", "Roofer"], await CompanyNamesAsync(api, "tag=%20Juniper%20County%20"));
        Assert.Empty(await CompanyNamesAsync(api, "tag=roof"));                  // whole tags only, not substrings
        Assert.Equal(["Their Roofer"], await CompanyNamesAsync(other, "tag=roofing"));

        var people = await api.GetAsync<PagedResult<PersonDto>>("/api/v1/people?tag=vip");
        Assert.Equal(["Mike"], people.Items.Select(p => p.Name));

        // A tag that looks like JSON or SQL stays a plain parameter.
        Assert.Empty(await CompanyNamesAsync(api, "tag=" + Uri.EscapeDataString("\"]' OR 1=1 --")));
    }

    [Fact]
    public async Task Deals_sort_by_value_exactly_with_missing_values_last_both_ways()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();

        // The first two differ only in the last cent, beyond double precision: ordering must use numeric, not double.
        decimal?[] values = [9_999_999_999_999_999.99m, 9_999_999_999_999_999.98m, null, 99.99m, 0m, 12500.75m, null];
        foreach (var (value, i) in values.Select((v, i) => (v, i)))
        {
            await api.CreateDealAsync($"Deal {i}", company.Id, extra: new { value });
        }

        var ascending = await DealValuesAsync(api, "sortBy=value");
        var descending = await DealValuesAsync(api, "sortBy=value&sortDescending=true");

        Assert.Equal([0m, 99.99m, 12500.75m, 9_999_999_999_999_999.98m, 9_999_999_999_999_999.99m, null, null], ascending);
        Assert.Equal([9_999_999_999_999_999.99m, 9_999_999_999_999_999.98m, 12500.75m, 99.99m, 0m, null, null], descending);
    }

    [Fact]
    public async Task People_search_matches_the_company_name_case_insensitively()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var acme = await api.CreateCompanyAsync("Acme Roofing");
        var zenith = await api.CreateCompanyAsync("Zenith Bakery");
        await api.CreatePersonAsync("Mike Jones", acme.Id);
        await api.CreatePersonAsync("Ana Lima", zenith.Id);
        await api.CreatePersonAsync("No Company");

        var other = await CrmApi.SignUpAsync(factory);
        await other.CreatePersonAsync("Their Mike", (await other.CreateCompanyAsync("ACME Roofing")).Id);

        Assert.Equal(["Mike Jones"], await PersonNamesAsync(api, "ROOFING"));
        Assert.Equal(["Mike Jones"], await PersonNamesAsync(api, "acme ro"));
        Assert.Equal(["Ana Lima"], await PersonNamesAsync(api, "zEnItH"));
        Assert.Equal(["Ana Lima"], await PersonNamesAsync(api, "LIMA"));
    }

    [Fact]
    public async Task Search_is_case_insensitive_everywhere_and_wildcards_match_themselves()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync("100% Roofing_Co", new { city = "MAPLETON" });
        await api.CreateCompanyAsync("1000 Roofing Co");
        await api.CreateDealAsync("Big ROOF Job", company.Id);
        await api.LogAsync(ActivityType.Note, ActivityDirection.Internal, "Wants a QUOTE by Friday", companyId: company.Id);
        await api.CreateTaskAsync("Send the Quote", companyId: company.Id);

        Assert.Equal(["100% Roofing_Co"], await CompanyNamesAsync(api, "search=" + Uri.EscapeDataString("0%")));
        Assert.Equal(["100% Roofing_Co"], await CompanyNamesAsync(api, "search=" + Uri.EscapeDataString("g_c")));
        Assert.Equal(["100% Roofing_Co"], await CompanyNamesAsync(api, "search=mapleton"));
        Assert.Equal(2, (await CompanyNamesAsync(api, "search=rOoFiNg")).Count);

        Assert.Single((await api.GetAsync<PagedResult<DealDto>>("/api/v1/deals?search=roof")).Items);
        Assert.Single((await api.GetAsync<PagedResult<ActivityDto>>("/api/v1/activities?search=quote")).Items);
        Assert.Single((await api.GetAsync<PagedResult<TaskDto>>("/api/v1/tasks?search=QUOTE")).Items);
    }

    [Fact]
    public async Task Jsonb_tags_date_decimal_and_timestamps_round_trip_exactly()
    {
        var api = await CrmApi.SignUpAsync(factory);

        var company = await api.CreateCompanyAsync("Round Trip Co");
        var tags = await api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{company.Id}/tags",
            new { tags = new[] { "Ünïcode tag", "  roofing ", "ROOFING", "with \"quotes\"", "comma, and [brackets]" } });
        Assert.Equal(["ünïcode tag", "roofing", "with \"quotes\"", "comma, and [brackets]"], tags.Tags);

        var deal = await api.CreateDealAsync("Exact", company.Id, extra: new
        {
            value = 1_234_567_890_123_456.78m,
            expiresOn = new DateOnly(2027, 2, 28),
            expectedCloseOn = new DateOnly(2028, 2, 29),
        });

        // An instant with 100 ns digits: PostgreSQL keeps microseconds, and the create response must already agree.
        var occurred = new DateTime(2026, 12, 15, 14, 30, 12, DateTimeKind.Utc).AddTicks(1_234_567);
        var activity = await api.LogAsync(ActivityType.Note, ActivityDirection.Internal, "Precision", companyId: company.Id, occurredUtc: occurred);
        Assert.Equal(occurred.AddTicks(-7), activity.OccurredUtc);

        var readCompany = (await api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{company.Id}")).Company;
        Assert.Equal(tags.Tags, readCompany.Tags);
        Assert.Equal((tags.CreatedUtc, tags.UpdatedUtc), (readCompany.CreatedUtc, readCompany.UpdatedUtc));

        var readDeal = await api.GetAsync<DealDto>($"/api/v1/deals/{deal.Id}");
        Assert.Equal(deal, readDeal);
        Assert.Equal(1_234_567_890_123_456.78m, readDeal.Value);
        Assert.Equal((new DateOnly(2027, 2, 28), new DateOnly(2028, 2, 29)), (readDeal.ExpiresOn, readDeal.ExpectedCloseOn));

        var readActivity = (await api.GetAsync<PagedResult<ActivityDto>>($"/api/v1/activities?companyId={company.Id}")).Items.Single();
        Assert.Equal(activity, readActivity);

        // And in the database itself: jsonb, date and numeric(18,2) as stored.
        var row = await factory.QueryDbAsync(db => db.Deals.IgnoreQueryFilters([Infrastructure.Persistence.QueryFilterNames.Tenant])
            .Where(d => d.Id == deal.Id).Select(d => new { d.Value, d.ExpiresOn }).SingleAsync());
        Assert.Equal((1_234_567_890_123_456.78m, new DateOnly(2027, 2, 28)), (row.Value!.Value, row.ExpiresOn!.Value));
        var storedTags = await factory.QueryDbAsync(db => db.Database
            .SqlQuery<string>($"SELECT \"Tags\"::text AS \"Value\" FROM \"Companies\" WHERE \"Id\" = {company.Id}")
            .SingleAsync());
        Assert.Equal(tags.Tags, System.Text.Json.JsonSerializer.Deserialize<string[]>(storedTags));
    }

    [Fact]
    public async Task Values_with_more_than_two_decimals_are_refused_not_rounded()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();

        var response = await api.Http.PostAsJsonAsync("/api/v1/deals", new { title = "Too precise", companyId = company.Id, value = 10.005m });

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.False(await factory.QueryDbAsync(db => db.Deals.IgnoreQueryFilters().AnyAsync(d => d.AccountId == api.AccountId)));
    }

    private static Task<System.Text.Json.JsonElement> SetTagsAsync(CrmApi api, string resource, Guid id, params string[] tags) =>
        api.SendOkAsync<System.Text.Json.JsonElement>(HttpMethod.Put, $"/api/v1/{resource}/{id}/tags", new { tags });

    private static async Task<List<string>> CompanyNamesAsync(CrmApi api, string query) =>
        (await api.GetAsync<PagedResult<CompanyDto>>($"/api/v1/companies?{query}")).Items.Select(c => c.Name).ToList();

    private static async Task<List<string>> PersonNamesAsync(CrmApi api, string search) =>
        (await api.GetAsync<PagedResult<PersonDto>>($"/api/v1/people?search={Uri.EscapeDataString(search)}")).Items.Select(p => p.Name).ToList();

    private static async Task<List<decimal?>> DealValuesAsync(CrmApi api, string query) =>
        (await api.GetAsync<PagedResult<DealDto>>($"/api/v1/deals?{query}")).Items.Select(d => d.Value).ToList();
}

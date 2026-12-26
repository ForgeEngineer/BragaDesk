using System.Net;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Deals;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.IntegrationTests.Import;
using BragaDesk.IntegrationTests.Persistence;
using BragaDesk.IntegrationTests.Postgres;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Crm;

/// <summary>The preset views, the reachable filter and the view counts.</summary>
public sealed class CompanyViewTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    private static readonly DateTime Monday = new(2026, 12, 14, 15, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Contact_views_follow_the_latest_contact_through_company_people_and_deals()
    {
        var api = await CrmApi.SignUpAsync(factory);

        // Each way an activity can belong to a company: directly, through a person, through a deal.
        foreach (var link in new[] { "company", "person", "deal" })
        {
            var company = await api.CreateCompanyAsync($"Via {link}");
            var person = await api.CreatePersonAsync("Ana", company.Id);
            var deal = await api.CreateDealAsync("Roof", company.Id);
            Task LogAsync(ActivityDirection direction, int day) => api.LogAsync(
                direction == ActivityDirection.Internal ? ActivityType.Note : ActivityType.Email,
                direction,
                companyId: link == "company" ? company.Id : null,
                personId: link == "person" ? person.Id : null,
                dealId: link == "deal" ? deal.Id : null,
                occurredUtc: Monday.AddDays(day));

            await LogAsync(ActivityDirection.Internal, 0);
            Assert.Equal((true, false), await InViewsAsync(api, company.Id));      // a note is not contact

            await LogAsync(ActivityDirection.Outbound, 1);
            Assert.Equal((false, true), await InViewsAsync(api, company.Id));

            await LogAsync(ActivityDirection.Inbound, 3);
            Assert.Equal((false, false), await InViewsAsync(api, company.Id));

            await LogAsync(ActivityDirection.Outbound, 2);                          // logged late, happened before the reply
            Assert.Equal((false, false), await InViewsAsync(api, company.Id));

            await LogAsync(ActivityDirection.Outbound, 4);
            await LogAsync(ActivityDirection.Internal, 5);
            Assert.Equal((false, true), await InViewsAsync(api, company.Id));
        }
    }

    [Fact]
    public async Task The_reply_and_the_message_may_hang_on_different_records_of_the_company()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();
        var person = await api.CreatePersonAsync("Ana", company.Id);
        await api.LogAsync(ActivityType.Email, ActivityDirection.Outbound, companyId: company.Id, occurredUtc: Monday);
        await api.LogAsync(ActivityType.Email, ActivityDirection.Inbound, personId: person.Id, occurredUtc: Monday.AddDays(1));

        Assert.Equal((false, false), await InViewsAsync(api, company.Id));
    }

    [Fact]
    public async Task A_deleted_activity_is_not_contact()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();
        var call = await api.LogAsync(companyId: company.Id);
        await api.SendAsync(HttpMethod.Delete, $"/api/v1/activities/{call.Id}");

        Assert.Equal((true, false), await InViewsAsync(api, company.Id));
    }

    [Fact]
    public async Task Do_not_contact_companies_leave_the_contact_views()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var never = await api.CreateCompanyAsync("Never");
        var waiting = await api.CreateCompanyAsync("Waiting");
        await api.LogAsync(companyId: waiting.Id);
        Assert.Equal(((true, false), (false, true)), (await InViewsAsync(api, never.Id), await InViewsAsync(api, waiting.Id)));

        foreach (var company in new[] { never, waiting })
        {
            await api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{company.Id}/do-not-contact", new { doNotContact = true });
            Assert.Equal((false, false), await InViewsAsync(api, company.Id));
        }

        Assert.Equal(new CompanyViewCounts(2, 0, 0, 0, 0), await CountsAsync(api));
    }

    [Fact]
    public async Task Active_deal_and_customers_views()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var open = await api.CreateCompanyAsync("Open");
        await api.CreateDealAsync("Roof", open.Id);
        var won = await api.CreateCompanyAsync("Won", new { status = RelationshipStatus.Customer });
        var deal = await api.CreateDealAsync("Roof", won.Id);
        await api.SendOkAsync<DealDto>(HttpMethod.Post, $"/api/v1/deals/{deal.Id}/won");
        await api.CreateCompanyAsync("Past", new { status = RelationshipStatus.PastCustomer });

        Assert.Equal(["Open"], await NamesAsync(api, "view=activeDeal"));
        Assert.Equal(["Won"], await NamesAsync(api, "view=customers"));
        Assert.Equal(["Won"], await NamesAsync(api, "VIEW=Customers"));
    }

    [Fact]
    public async Task Reachable_needs_a_way_to_reach_the_company_or_someone_in_it()
    {
        var api = await CrmApi.SignUpAsync(factory);
        await api.CreateCompanyAsync("Phone", new { phone = "704-555-0100" });
        await api.CreateCompanyAsync("Email", new { email = "a@b.example" });
        await api.CreateCompanyAsync("Website only", new { website = "acme.example" });
        await api.CreatePersonAsync("Nameless reach", (await api.CreateCompanyAsync("Person without details")).Id);
        await api.CreatePersonAsync("P", (await api.CreateCompanyAsync("Person email")).Id, new { email = "a@b.example" });
        await api.CreatePersonAsync("P", (await api.CreateCompanyAsync("Person phone")).Id, new { phone = "704-555-0100" });
        await api.CreatePersonAsync("P", (await api.CreateCompanyAsync("Person LinkedIn")).Id, new { linkedInUrl = "https://l.example/p" });
        var gone = await api.CreatePersonAsync("P", (await api.CreateCompanyAsync("Person deleted")).Id, new { email = "a@b.example" });
        await api.SendAsync(HttpMethod.Delete, $"/api/v1/people/{gone.Id}");

        Assert.Equal(["Email", "Person email", "Person LinkedIn", "Person phone", "Phone"], (await NamesAsync(api, "reachable=true")).Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(["Person deleted", "Person without details", "Website only"], await NamesAsync(api, "reachable=false"));
    }

    [Fact]
    public async Task Views_and_counts_combine_with_search_and_filters_and_stay_in_the_account()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var stranger = await CrmApi.SignUpAsync(factory);
        await stranger.ImportAsync(ImportFiles.Seed("maple-county-prospects.xlsx"), "juniper county");
        await api.ImportAsync(ImportFiles.Seed("maple-county-prospects.xlsx"), "juniper county");
        await api.ImportAsync(ImportFiles.Seed("cedar-county-prospects.xlsx"), "cedar county");
        var customer = await api.CreateCompanyAsync("Plain Customer", new { status = RelationshipStatus.Customer });
        await api.CreateDealAsync("Roof", customer.Id);
        await api.LogAsync(companyId: customer.Id);

        // The import's notes are not contact.
        Assert.Equal(new CompanyViewCounts(13, 12, 1, 1, 1), await CountsAsync(api));
        Assert.Equal(new CompanyViewCounts(6, 6, 0, 0, 0), await CountsAsync(api, "tag=juniper%20county"));
        Assert.Equal(new CompanyViewCounts(11, 11, 0, 0, 0), await CountsAsync(api, "reachable=true"));
        Assert.Equal(new CompanyViewCounts(1, 1, 0, 0, 0), await CountsAsync(api, "search=bakery"));
        Assert.Equal(new CompanyViewCounts(1, 0, 1, 1, 1), await CountsAsync(api, "status=2&doNotContact=false&source=7"));

        // Every count is the total of that view under the same filters.
        foreach (var filters in new[] { "", "&tag=cedar%20county&reachable=true", "&search=co&status=1" })
        {
            var counts = await CountsAsync(api, filters.TrimStart('&'));
            Assert.Equal(
                (counts.All, counts.NeverContacted, counts.WaitingOnReply, counts.ActiveDeal, counts.Customers),
                (await TotalAsync(api, filters), await TotalAsync(api, "neverContacted" + filters), await TotalAsync(api, "waitingOnReply" + filters),
                    await TotalAsync(api, "activeDeal" + filters), await TotalAsync(api, "customers" + filters)));
        }

        foreach (var bad in new[] { "/api/v1/companies?view=nonsense", "/api/v1/companies?view=99", "/api/v1/companies/view-counts?status=99" })
        {
            await ProblemAsync(await api.Http.GetAsync(bad), HttpStatusCode.UnprocessableEntity, "validation_failed");
        }
    }

    /// <summary>
    /// 1,500 companies right after a bulk load, before PostgreSQL has statistics on them: the state in which a bad query
    /// shape took over 30 seconds. The limit is generous; these take milliseconds.
    /// </summary>
    [Fact]
    public async Task Views_stay_fast_with_1500_companies()
    {
        await using var lab = await SpeedLab.CreateAsync();
        var api = await CrmApi.SignUpAsync(lab.Factory);
        var rows = new List<object>();
        for (var i = 0; i < 1500; i++)
        {
            var company = Company.Create(api.AccountId, $"Company {i:0000}");
            var people = Enumerable.Range(0, 3).Select(n => Person.Create(api.AccountId, $"Person {n}", company.Id)).ToArray();
            rows.Add(company);
            rows.AddRange(people);
            rows.Add(Activity.Create(api.AccountId, ActivityType.Note, ActivityDirection.Internal, Monday, "Imported", company.Id));
            if (i % 3 == 0)
            {
                var deal = Deal.Create(api.AccountId, "Roof", company.Id, null);
                rows.Add(deal);
                rows.Add(Activity.Create(api.AccountId, ActivityType.Call, ActivityDirection.Outbound, Monday, "Called", company.Id));
                rows.Add(Activity.Create(api.AccountId, ActivityType.Call, ActivityDirection.Outbound, Monday.AddDays(1), "Called", personId: people[1].Id));
                rows.Add(Activity.Create(api.AccountId, ActivityType.Call, i % 2 == 0 ? ActivityDirection.Inbound : ActivityDirection.Outbound, Monday.AddDays(2), "Called", dealId: deal.Id));
            }
        }

        await lab.SeedAsync(rows);
        var limit = TimeSpan.FromSeconds(5);

        Assert.Equal(1000, await TotalAsync(api, "neverContacted").WaitAsync(limit));
        Assert.Equal(250, await TotalAsync(api, "waitingOnReply").WaitAsync(limit));
        Assert.Equal(500, await TotalAsync(api, "activeDeal").WaitAsync(limit));
        Assert.Equal(new CompanyViewCounts(1500, 1000, 250, 500, 0), await CountsAsync(api).WaitAsync(limit));
        Assert.Equal(1500, (await api.GetAsync<PagedResult<CompanyDto>>("/api/v1/companies?reachable=false&pageSize=100").WaitAsync(limit)).TotalCount);
    }

    private static async Task<(bool NeverContacted, bool WaitingOnReply)> InViewsAsync(CrmApi api, Guid companyId)
    {
        async Task<bool> InAsync(string view) =>
            (await api.GetAsync<PagedResult<CompanyDto>>($"/api/v1/companies?view={view}")).Items.Any(c => c.Id == companyId);
        return (await InAsync("neverContacted"), await InAsync("waitingOnReply"));
    }

    private static Task<CompanyViewCounts> CountsAsync(CrmApi api, string filters = "") =>
        api.GetAsync<CompanyViewCounts>($"/api/v1/companies/view-counts?{filters}");

    private static async Task<int> TotalAsync(CrmApi api, string view) =>
        (await api.GetAsync<PagedResult<CompanyDto>>($"/api/v1/companies?view={view}")).TotalCount;

    private static async Task<IReadOnlyList<string>> NamesAsync(CrmApi api, string query) =>
        (await api.GetAsync<PagedResult<CompanyDto>>($"/api/v1/companies?{query}")).Items.Select(c => c.Name).ToList();
}

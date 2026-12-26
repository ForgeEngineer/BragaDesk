using System.Net;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Domain.Enums;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Crm;

/// <summary>/api/v1/companies through real HTTP with real tokens.</summary>
public sealed class CompanyEndpointsTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    [Fact]
    public async Task Create_get_update_status_doNotContact_tags_happy_path()
    {
        var api = await CrmApi.SignUpAsync(factory);

        var created = await api.CreateCompanyAsync("  Acme Roofing  ", new
        {
            website = "acme.example",
            city = "Mapleton",
            state = "NC",
            status = RelationshipStatus.Lead,
            source = Source.Referral,
            tags = new[] { " Roofing ", "roofing", "Juniper County" },
        });
        Assert.Equal("Acme Roofing", created.Name);
        Assert.Equal(Source.Referral, created.Source);
        Assert.Equal(["roofing", "juniper county"], created.Tags);

        var updated = await api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{created.Id}", new
        {
            name = "Acme Roofing LLC",
            website = "",
            phone = "704-555-0100",
            email = "office@acme.example",
            industry = "Construction",
            city = "Mapleton",
            state = "NC",
            source = Source.Website,
        });
        Assert.Equal("Acme Roofing LLC", updated.Name);
        Assert.Null(updated.Website);
        Assert.Equal("704-555-0100", updated.Phone);

        var status = await api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{created.Id}/status", new { status = RelationshipStatus.Customer });
        Assert.Equal(RelationshipStatus.Customer, status.Status);

        var dnc = await api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{created.Id}/do-not-contact", new { doNotContact = true });
        Assert.True(dnc.DoNotContact);

        var tags = await api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{created.Id}/tags", new { tags = new[] { "VIP" } });
        Assert.Equal(["vip"], tags.Tags);

        var details = await api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{created.Id}");
        Assert.Equal("Acme Roofing LLC", details.Company.Name);
        Assert.Equal(new CompanyCounts(0, 0, 0), details.Counts);
    }

    [Fact]
    public async Task Get_by_id_counts_people_open_deals_and_open_tasks()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();
        var mike = await api.CreatePersonAsync("Mike", company.Id);
        await api.CreatePersonAsync("Sue", company.Id);
        var deleted = await api.CreatePersonAsync("Gone", company.Id);
        await api.SendAsync(HttpMethod.Delete, $"/api/v1/people/{deleted.Id}");
        await api.CreateDealAsync("Open", company.Id);
        var won = await api.CreateDealAsync("Won", company.Id);
        await api.SendOkAsync<object>(HttpMethod.Post, $"/api/v1/deals/{won.Id}/won");
        await api.CreateDealAsync("Person only", personId: mike.Id);
        await api.CreateTaskAsync("Open task", companyId: company.Id);
        var done = await api.CreateTaskAsync("Done task", companyId: company.Id);
        await api.SendOkAsync<object>(HttpMethod.Post, $"/api/v1/tasks/{done.Id}/complete");

        var details = await api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{company.Id}");

        Assert.Equal(new CompanyCounts(People: 2, OpenDeals: 1, OpenTasks: 1), details.Counts);
    }

    [Fact]
    public async Task List_search_filters_and_sort_apply()
    {
        var api = await CrmApi.SignUpAsync(factory);
        await api.CreateCompanyAsync("Alpha Bakery", new { city = "Mapleton", status = RelationshipStatus.Customer, source = Source.Referral, tags = new[] { "food" } });
        await api.CreateCompanyAsync("Beta Builders", new { website = "mapleton-builders.example", source = Source.LinkedIn, tags = new[] { "construction", "food" } });
        await api.CreateCompanyAsync("Gamma Glass", new { city = "Pinefield", doNotContact = true });

        Assert.Equal(["Alpha Bakery", "Beta Builders"], await NamesAsync(api, "?search=MAPLETON"));
        Assert.Equal(["Alpha Bakery"], await NamesAsync(api, $"?status={(int)RelationshipStatus.Customer}"));
        Assert.Equal(["Beta Builders"], await NamesAsync(api, $"?source={(int)Source.LinkedIn}"));
        Assert.Equal(["Alpha Bakery", "Beta Builders"], await NamesAsync(api, "?tag=%20Food%20"));
        Assert.Equal(["Beta Builders"], await NamesAsync(api, "?tag=construction"));
        Assert.Equal(["Gamma Glass"], await NamesAsync(api, "?doNotContact=true"));
        Assert.Equal(["Gamma Glass", "Beta Builders", "Alpha Bakery"], await NamesAsync(api, "?sortBy=createdUtc&sortDescending=true"));

        var page = await api.GetAsync<PagedResult<CompanyDto>>("/api/v1/companies?pageSize=2&page=2");
        Assert.Equal(3, page.TotalCount);
        Assert.Equal(["Gamma Glass"], page.Items.Select(c => c.Name));
    }

    [Fact]
    public async Task Invalid_input_returns_422_with_field_errors()
    {
        var api = await CrmApi.SignUpAsync(factory);

        var blank = await api.Http.PostAsJsonAsync("/api/v1/companies", new { name = "  " });
        var problem = await ProblemAsync(blank, HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("name", out _));

        var badEnum = await api.Http.PostAsJsonAsync("/api/v1/companies", new { name = "X", status = 99 });
        problem = await ProblemAsync(badEnum, HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("status", out _));

        var tooManyTags = await api.Http.PostAsJsonAsync("/api/v1/companies", new { name = "X", tags = Enumerable.Range(0, 21).Select(i => $"t{i}") });
        problem = await ProblemAsync(tooManyTags, HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("tags", out _));

        var badEmail = await api.Http.PostAsJsonAsync("/api/v1/companies", new { name = "X", email = "not-an-email" });
        await ProblemAsync(badEmail, HttpStatusCode.UnprocessableEntity, "validation_failed");

        var enumAsString = await api.Http.PostAsJsonAsync("/api/v1/companies", new { name = "X", status = "Customer" });
        await ProblemAsync(enumAsString, HttpStatusCode.UnprocessableEntity, "validation_failed");

        var badFilter = await api.Http.GetAsync("/api/v1/companies?status=42");
        await ProblemAsync(badFilter, HttpStatusCode.UnprocessableEntity, "validation_failed");

        var page = await api.GetAsync<PagedResult<CompanyDto>>("/api/v1/companies");
        Assert.Equal(0, page.TotalCount);
    }

    [Fact]
    public async Task Delete_is_refused_with_has_dependents_until_people_and_open_deals_are_gone()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();
        var person = await api.CreatePersonAsync("Mike", company.Id);
        var deal = await api.CreateDealAsync("Deal", company.Id);

        var refused = await api.SendAsync(HttpMethod.Delete, $"/api/v1/companies/{company.Id}");
        var problem = await ProblemAsync(refused, HttpStatusCode.Conflict, "has_dependents");
        Assert.Equal(1, problem.GetProperty("dependents").GetProperty("people").GetInt32());
        Assert.Equal(1, problem.GetProperty("dependents").GetProperty("openDeals").GetInt32());
        await api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{company.Id}");

        await api.SendOkAsync<object>(HttpMethod.Post, $"/api/v1/deals/{deal.Id}/lost", new { reason = "Went elsewhere" });
        await api.SendOkAsync<object>(HttpMethod.Delete, $"/api/v1/people/{person.Id}/company");

        var deleted = await api.SendAsync(HttpMethod.Delete, $"/api/v1/companies/{company.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Http.GetAsync($"/api/v1/companies/{company.Id}")).StatusCode);

        var row = await factory.QueryDbAsync(db => db.Companies.IgnoreQueryFilters().SingleAsync(c => c.Id == company.Id));
        Assert.True(row.IsDeleted);
    }

    [Fact]
    public async Task Timeline_merges_company_person_and_deal_activities_newest_first()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();
        var person = await api.CreatePersonAsync("Mike", company.Id);
        var deal = await api.CreateDealAsync("Deal", company.Id);
        var personDeal = await api.CreateDealAsync("Mike's own deal", personId: person.Id);
        var other = await api.CreateCompanyAsync("Other Co");
        var t0 = new DateTime(2026, 12, 1, 15, 0, 0, DateTimeKind.Utc);

        await api.LogAsync(ActivityType.Note, ActivityDirection.Internal, "company note", companyId: company.Id, occurredUtc: t0);
        await api.LogAsync(ActivityType.Call, ActivityDirection.Outbound, "called Mike", personId: person.Id, occurredUtc: t0.AddHours(1));
        await api.LogAsync(ActivityType.Email, ActivityDirection.Inbound, "deal email", dealId: deal.Id, occurredUtc: t0.AddHours(2));
        await api.LogAsync(ActivityType.Note, ActivityDirection.Internal, "other company", companyId: other.Id, occurredUtc: t0.AddHours(3));
        await api.LogAsync(ActivityType.Note, ActivityDirection.Internal, "deal of a person, no company", dealId: personDeal.Id, occurredUtc: t0.AddHours(4));
        var gone = await api.LogAsync(ActivityType.Note, ActivityDirection.Internal, "deleted", companyId: company.Id, occurredUtc: t0.AddHours(5));
        await api.SendAsync(HttpMethod.Delete, $"/api/v1/activities/{gone.Id}");

        var timeline = await api.GetAsync<PagedResult<ActivityDto>>($"/api/v1/companies/{company.Id}/timeline");

        Assert.Equal(["deal email", "called Mike", "company note"], timeline.Items.Select(a => a.Summary));

        var paged = await api.GetAsync<PagedResult<ActivityDto>>($"/api/v1/companies/{company.Id}/timeline?pageSize=2&page=2");
        Assert.Equal(3, paged.TotalCount);
        Assert.Equal(["company note"], paged.Items.Select(a => a.Summary));
    }

    private static async Task<IReadOnlyList<string>> NamesAsync(CrmApi api, string query) =>
        (await api.GetAsync<PagedResult<CompanyDto>>($"/api/v1/companies{query}")).Items.Select(c => c.Name).ToList();
}

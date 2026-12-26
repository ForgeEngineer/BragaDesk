using System.Net;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Tags;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.People;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.IntegrationTests.Persistence;
using BragaDesk.IntegrationTests.Postgres;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Crm;

/// <summary>Batch 6B: several tags at once, tag counts under the other filters, "best to contact first", missing next steps.</summary>
public sealed class ListImprovementTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    [Theory]
    [InlineData("companies")]
    [InlineData("people")]
    public async Task Several_tags_mean_all_of_them_and_stay_in_the_account(string list)
    {
        var api = await CrmApi.SignUpAsync(factory);
        var stranger = await CrmApi.SignUpAsync(factory);
        async Task AddAsync(CrmApi who, string name, params string[] tags) =>
            await who.PostAsync<object>($"/api/v1/{list}", new { name, tags });
        await AddAsync(stranger, "Theirs", "juniper county", "hiring now");
        await AddAsync(api, "Both", "hiring now", "roofing", "juniper county");
        await AddAsync(api, "County only", "juniper county");
        await AddAsync(api, "Hiring only", "hiring now");

        Assert.Equal(["Both", "County only"], await NamesAsync(api, list, "tag=juniper%20county"));
        Assert.Equal(["Both"], await NamesAsync(api, list, "tag=juniper%20county&tag=hiring%20now"));
        Assert.Equal(["Both"], await NamesAsync(api, list, "tag=%20HIRING%20now&tag=&tag=Juniper%20County"));
        Assert.Empty(await NamesAsync(api, list, "tag=juniper%20county&tag=nothing"));

        // Counts are what is left after choosing that tag as well.
        Assert.Equal(
            [new("hiring now", 1), new("juniper county", 1), new("roofing", 1)],
            await TagsAsync(api, list, "tag=hiring%20now&tag=juniper%20county"));
        Assert.Equal([new("juniper county", 2), new("hiring now", 1), new("roofing", 1)], await TagsAsync(api, list, "tag=juniper%20county"));
        Assert.Equal([new("juniper county", 1)], await TagsAsync(api, list, "search=only&tag=juniper%20county"));

        foreach (var path in new[] { "", "/tags" })
        {
            var tooLong = await api.Http.GetAsync($"/api/v1/{list}{path}?tag=ok&tag={new string('x', 51)}");
            var problem = await ProblemAsync(tooLong, HttpStatusCode.UnprocessableEntity, "validation_failed");
            Assert.True(problem.GetProperty("errors").TryGetProperty("tag", out _));
        }
    }

    [Fact]
    public async Task Company_tag_counts_follow_the_view_and_every_other_filter()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var called = await api.CreateCompanyAsync("Called", new { tags = new[] { "a", "b" }, phone = "704-555-0100" });
        await api.CreateCompanyAsync("Untouched", new { tags = new[] { "a" }, phone = "704-555-0101" });
        await api.CreateCompanyAsync("Unreachable", new { tags = new[] { "a", "c" } });
        await api.LogAsync(companyId: called.Id);

        Assert.Equal([new("a", 3), new("b", 1), new("c", 1)], await TagsAsync(api, "companies", ""));
        Assert.Equal([new("a", 2), new("c", 1)], await TagsAsync(api, "companies", "view=neverContacted"));
        Assert.Equal([new("a", 1)], await TagsAsync(api, "companies", "view=neverContacted&reachable=true"));
        await ProblemAsync(await api.Http.GetAsync("/api/v1/companies/tags?view=99"), HttpStatusCode.UnprocessableEntity, "validation_failed");
    }

    [Fact]
    public async Task People_tag_counts_follow_the_effective_status()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var customer = await api.CreateCompanyAsync("Customer", new { status = RelationshipStatus.Customer });
        await api.CreatePersonAsync("At a customer", customer.Id, new { tags = new[] { "vip" } });
        await api.CreatePersonAsync("On their own", extra: new { tags = new[] { "vip", "golf" } });

        Assert.Equal([new("vip", 1)], await TagsAsync(api, "people", $"status={(int)RelationshipStatus.Customer}"));
        Assert.Equal([new("golf", 1), new("vip", 1)], await TagsAsync(api, "people", $"status={(int)RelationshipStatus.Lead}"));
    }

    [Fact]
    public async Task Best_to_contact_first_puts_reachable_main_contacts_then_reachable_companies_then_the_rest()
    {
        var api = await CrmApi.SignUpAsync(factory);
        async Task<Guid> CompanyAsync(string name, object? company = null, object? person = null, bool primary = true)
        {
            var created = await api.CreateCompanyAsync(name, company);
            if (person is not null)
            {
                var contact = await api.CreatePersonAsync("P", created.Id, person);
                if (primary)
                {
                    await api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{created.Id}/primary-contact", new { personId = contact.Id });
                }
            }

            return created.Id;
        }

        await CompanyAsync("A nothing");
        await CompanyAsync("B main contact without details", person: new { });
        await CompanyAsync("C stop", new { phone = "704-555-0100", doNotContact = true }, new { email = "p@c.example" });
        await CompanyAsync("D company phone", new { phone = "704-555-0101" });
        await CompanyAsync("E someone else", person: new { email = "p@e.example" }, primary: false);
        await CompanyAsync("F main contact asked us to stop", new { email = "f@f.example" }, new { phone = "704-555-0102", doNotContact = true });
        await CompanyAsync("Z main LinkedIn", person: new { linkedInUrl = "https://l.example/z" });
        await CompanyAsync("Y main phone", person: new { phone = "704-555-0103" });

        string[] expected =
        [
            "Y main phone", "Z main LinkedIn",
            "D company phone", "E someone else", "F main contact asked us to stop",
            "A nothing", "B main contact without details", "C stop",
        ];
        Assert.Equal(expected, await NamesAsync(api, "companies", "sortBy=bestContact"));
        Assert.Equal(expected, (await NamesAsync(api, "companies", "sortBy=BESTCONTACT&pageSize=3"))
            .Concat(await NamesAsync(api, "companies", "sortBy=bestContact&pageSize=3&page=2"))
            .Concat(await NamesAsync(api, "companies", "sortBy=bestContact&pageSize=3&page=3")));
        Assert.Equal(expected.Where(n => n != "C stop"), await NamesAsync(api, "companies", "sortBy=bestContact&view=neverContacted"));
    }

    [Fact]
    public async Task A_missing_next_step_is_flagged_only_after_contact_or_with_an_open_deal()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();
        async Task<bool> NeedsAsync()
        {
            var row = (await api.GetAsync<PagedResult<CompanyDto>>("/api/v1/companies")).Items.Single();
            Assert.Equal(row.NeedsNextStep, (await api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{company.Id}")).Company.NeedsNextStep);
            return row.NeedsNextStep;
        }

        await api.LogAsync(ActivityType.Note, ActivityDirection.Internal, companyId: company.Id);
        Assert.False(await NeedsAsync());

        var deal = await api.CreateDealAsync("Roof", company.Id);
        Assert.True(await NeedsAsync());
        await api.SendAsync(HttpMethod.Post, $"/api/v1/deals/{deal.Id}/lost", new { });
        Assert.False(await NeedsAsync());

        var person = await api.CreatePersonAsync("Ana", company.Id);
        await api.LogAsync(personId: person.Id);
        Assert.True(await NeedsAsync());

        await api.CreateTaskAsync(companyId: company.Id);
        Assert.False(await NeedsAsync());
    }

    /// <summary>As in CompanyViewTests: 1,500 companies right after a bulk load, before PostgreSQL has statistics.</summary>
    [Fact]
    public async Task Tags_and_best_contact_stay_fast_with_1500_companies()
    {
        await using var lab = await SpeedLab.CreateAsync();
        var api = await CrmApi.SignUpAsync(lab.Factory);
        var rows = new List<object>();
        for (var i = 0; i < 1500; i++)
        {
            var company = Company.Create(api.AccountId, $"Company {i:0000}");
            company.SetTags(i % 2 == 0 ? ["juniper county", "hiring now"] : ["juniper county"]);
            rows.Add(company);
            for (var n = 0; n < 3; n++)
            {
                var person = Person.Create(api.AccountId, $"Person {n}", company.Id);
                person.UpdateDetails(person.Name, null, null, i % 5 == 0 ? "704-555-0100" : null, null, Source.Import);
                if (n == 0)
                {
                    person.MakePrimaryContact();
                }

                rows.Add(person);
            }

            if (i % 3 == 0)
            {
                rows.Add(Activity.Create(api.AccountId, ActivityType.Call, ActivityDirection.Outbound, DateTime.UtcNow, "Called", company.Id));
            }
        }

        await lab.SeedAsync(rows);
        var limit = TimeSpan.FromSeconds(5);
        const string query = "tag=juniper%20county&tag=hiring%20now&view=neverContacted";

        var page = await api.GetAsync<PagedResult<CompanyDto>>($"/api/v1/companies?{query}&sortBy=bestContact&pageSize=100").WaitAsync(limit);
        Assert.Equal((500, "Company 0010"), (page.TotalCount, page.Items[0].Name));
        Assert.Equal([new("hiring now", 500), new("juniper county", 500)], await TagsAsync(api, "companies", query).WaitAsync(limit));
        await api.GetAsync<PagedResult<CompanyDto>>("/api/v1/companies?sortBy=bestContact&pageSize=100&page=15").WaitAsync(limit);
    }

    private static Task<List<TagCount>> TagsAsync(CrmApi api, string list, string query) =>
        api.GetAsync<List<TagCount>>($"/api/v1/{list}/tags?{query}");

    private static async Task<IReadOnlyList<string>> NamesAsync(CrmApi api, string list, string query) => list == "people"
        ? (await api.GetAsync<PagedResult<PersonDto>>($"/api/v1/people?{query}")).Items.Select(p => p.Name).ToList()
        : (await api.GetAsync<PagedResult<CompanyDto>>($"/api/v1/companies?{query}")).Items.Select(c => c.Name).ToList();
}

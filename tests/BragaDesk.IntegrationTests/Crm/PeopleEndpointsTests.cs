using System.Net;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.People;
using BragaDesk.Domain.Enums;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Crm;

public sealed class PeopleEndpointsTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    [Fact]
    public async Task Create_in_a_company_shows_company_name_and_effective_values()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync("Acme", new { status = RelationshipStatus.Customer, doNotContact = true });

        var created = await api.CreatePersonAsync("Rod (Rodrick) Pennywhistle", company.Id, new
        {
            title = "Owner",
            email = "rod@acme.example",
            linkedInUrl = "https://linkedin.example/rod",
            status = RelationshipStatus.Lead,
            tags = new[] { "Decision Maker" },
        });

        Assert.Equal("Acme", created.CompanyName);
        Assert.Equal(RelationshipStatus.Lead, created.Status);
        Assert.Equal(RelationshipStatus.Customer, created.EffectiveStatus);
        Assert.False(created.DoNotContact);
        Assert.True(created.EffectiveDoNotContact);
        Assert.Equal(["decision maker"], created.Tags);

        var fetched = await api.GetAsync<PersonDto>($"/api/v1/people/{created.Id}");
        AssertSame(created, fetched);
    }

    [Fact]
    public async Task Update_move_remove_status_doNotContact_tags_happy_path()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var acme = await api.CreateCompanyAsync("Acme", new { status = RelationshipStatus.PastCustomer });
        var person = await api.CreatePersonAsync("Mike");
        Assert.Null(person.CompanyId);

        var updated = await api.SendOkAsync<PersonDto>(HttpMethod.Put, $"/api/v1/people/{person.Id}", new
        {
            name = "Mike Jones", title = "GM", email = "mike@example.test", phone = "704-555-0101", linkedInUrl = "", source = Source.WalkIn,
        });
        Assert.Equal("Mike Jones", updated.Name);
        Assert.Equal(Source.WalkIn, updated.Source);

        var status = await api.SendOkAsync<PersonDto>(HttpMethod.Put, $"/api/v1/people/{person.Id}/status", new { status = RelationshipStatus.Customer });
        Assert.Equal(RelationshipStatus.Customer, status.EffectiveStatus);

        var moved = await api.SendOkAsync<PersonDto>(HttpMethod.Put, $"/api/v1/people/{person.Id}/company", new { companyId = acme.Id });
        Assert.Equal(acme.Id, moved.CompanyId);
        Assert.Equal(RelationshipStatus.PastCustomer, moved.EffectiveStatus);

        var refused = await api.SendAsync(HttpMethod.Put, $"/api/v1/people/{person.Id}/status", new { status = RelationshipStatus.Lead });
        await ProblemAsync(refused, HttpStatusCode.UnprocessableEntity, "status_from_company");

        var removed = await api.SendOkAsync<PersonDto>(HttpMethod.Delete, $"/api/v1/people/{person.Id}/company");
        Assert.Null(removed.CompanyId);
        Assert.Equal(RelationshipStatus.Customer, removed.EffectiveStatus);

        var dnc = await api.SendOkAsync<PersonDto>(HttpMethod.Put, $"/api/v1/people/{person.Id}/do-not-contact", new { doNotContact = true });
        Assert.True(dnc.EffectiveDoNotContact);

        var tags = await api.SendOkAsync<PersonDto>(HttpMethod.Put, $"/api/v1/people/{person.Id}/tags", new { tags = Array.Empty<string>() });
        Assert.Empty(tags.Tags);
    }

    [Fact]
    public async Task List_filters_on_effective_status_and_doNotContact_and_agrees_with_get_by_id()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var customerCo = await api.CreateCompanyAsync("Customer Co", new { status = RelationshipStatus.Customer, doNotContact = true });
        var leadCo = await api.CreateCompanyAsync("Lead Co");
        await api.CreatePersonAsync("Ann", customerCo.Id, new { status = RelationshipStatus.Lead });
        await api.CreatePersonAsync("Bob", leadCo.Id, new { status = RelationshipStatus.Customer, phone = "704-555-0199" });
        await api.CreatePersonAsync("Cat", extra: new { status = RelationshipStatus.Customer, source = Source.LinkedIn, tags = new[] { "vip" } });
        await api.CreatePersonAsync("Dan", extra: new { doNotContact = true, email = "dan@solo.example" });

        Assert.Equal(["Ann", "Cat"], await NamesAsync(api, $"?status={(int)RelationshipStatus.Customer}"));
        Assert.Equal(["Ann", "Dan"], await NamesAsync(api, "?doNotContact=true"));
        Assert.Equal(["Bob", "Cat"], await NamesAsync(api, "?doNotContact=false"));
        Assert.Equal(["Bob"], await NamesAsync(api, $"?companyId={leadCo.Id}"));
        Assert.Equal(["Cat"], await NamesAsync(api, $"?source={(int)Source.LinkedIn}"));
        Assert.Equal(["Cat"], await NamesAsync(api, "?tag=VIP"));
        Assert.Equal(["Ann"], await NamesAsync(api, "?search=customer%20co"));
        Assert.Equal(["Bob"], await NamesAsync(api, "?search=0199"));
        Assert.Equal(["Dan"], await NamesAsync(api, "?search=solo.example"));
        Assert.Equal(["Dan", "Cat", "Bob", "Ann"], await NamesAsync(api, "?sortBy=name&sortDescending=true"));

        // The SQL projection of the list and the domain helpers of get-by-id agree, person by person.
        var page = await api.GetAsync<PagedResult<PersonDto>>("/api/v1/people");
        foreach (var listed in page.Items)
        {
            var single = await api.GetAsync<PersonDto>($"/api/v1/people/{listed.Id}");
            AssertSame(single, listed);
        }
    }

    [Fact]
    public async Task Invalid_input_returns_422()
    {
        var api = await CrmApi.SignUpAsync(factory);

        var noName = await api.Http.PostAsJsonAsync("/api/v1/people", new { title = "No name" });
        var problem = await ProblemAsync(noName, HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("name", out _));

        var emptyCompany = await api.Http.PostAsJsonAsync("/api/v1/people", new { name = "X", companyId = Guid.Empty });
        problem = await ProblemAsync(emptyCompany, HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("companyId", out _));

        var longTag = await api.Http.PostAsJsonAsync("/api/v1/people", new { name = "X", tags = new[] { new string('t', 51) } });
        await ProblemAsync(longTag, HttpStatusCode.UnprocessableEntity, "validation_failed");
    }

    [Fact]
    public async Task Delete_is_refused_with_has_dependents_while_linked_to_open_deals()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var person = await api.CreatePersonAsync("Mike");
        var deal = await api.CreateDealAsync("Deal", personId: person.Id);

        var refused = await api.SendAsync(HttpMethod.Delete, $"/api/v1/people/{person.Id}");
        var problem = await ProblemAsync(refused, HttpStatusCode.Conflict, "has_dependents");
        Assert.Equal(1, problem.GetProperty("dependents").GetProperty("openDeals").GetInt32());

        await api.SendOkAsync<object>(HttpMethod.Post, $"/api/v1/deals/{deal.Id}/won");
        Assert.Equal(HttpStatusCode.NoContent, (await api.SendAsync(HttpMethod.Delete, $"/api/v1/people/{person.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Http.GetAsync($"/api/v1/people/{person.Id}")).StatusCode);
    }

    // Records compare lists by reference, so tags are compared separately.
    private static void AssertSame(PersonDto expected, PersonDto actual)
    {
        Assert.Equal(expected with { Tags = NoTags }, actual with { Tags = NoTags });
        Assert.Equal(expected.Tags, actual.Tags);
    }

    private static readonly string[] NoTags = [];

    private static async Task<IReadOnlyList<string>> NamesAsync(CrmApi api, string query) =>
        (await api.GetAsync<PagedResult<PersonDto>>($"/api/v1/people{query}")).Items.Select(p => p.Name).ToList();
}

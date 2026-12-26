using System.Net;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Deals;
using BragaDesk.Application.Features.People;
using BragaDesk.Domain.Entities;
using BragaDesk.IntegrationTests.Persistence;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Crm;

/// <summary>Primary contact of a company, and the proposal link of a deal.</summary>
public sealed class PrimaryContactTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    [Fact]
    public async Task Set_and_swap_shows_in_list_and_detail()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();
        var ana = await api.CreatePersonAsync("Ana", company.Id, new { title = "Owner" });
        var bo = await api.CreatePersonAsync("Bo", company.Id);
        Assert.Null((await DetailAsync(api, company.Id)).PrimaryContact);

        var set = await SetOkAsync(api, company.Id, ana.Id);
        Assert.Equal(new PrimaryContactDto(ana.Id, "Ana", "Owner", null, null, null, false), set.PrimaryContact);

        // There and back again: each swap clears the old one before it sets the new one.
        foreach (var next in new[] { bo, bo, ana, bo })
        {
            await SetOkAsync(api, company.Id, next.Id);
            Assert.Equal(next.Id, (await DetailAsync(api, company.Id)).PrimaryContact?.Id);
        }

        var listed = Assert.Single((await api.GetAsync<PagedResult<CompanyDto>>("/api/v1/companies")).Items);
        Assert.Equal(new PrimaryContactDto(bo.Id, "Bo", null, null, null, null, false), listed.PrimaryContact);
        Assert.Equal([false, true], (await api.GetAsync<PagedResult<PersonDto>>("/api/v1/people")).Items.Select(p => p.IsPrimaryContact));
    }

    [Fact]
    public async Task Simultaneous_swaps_all_succeed_and_leave_one_primary()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();
        var people = new List<PersonDto>();
        for (var i = 0; i < 5; i++)
        {
            people.Add(await api.CreatePersonAsync($"Person {i}", company.Id));
        }

        var responses = await Task.WhenAll(people.Select(p => SetAsync(api, company.Id, p.Id)));

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
        Assert.Single((await api.GetAsync<PagedResult<PersonDto>>("/api/v1/people")).Items, p => p.IsPrimaryContact);
    }

    [Fact]
    public async Task Moving_leaving_and_deleting_clear_the_flag()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync("From");
        var other = await api.CreateCompanyAsync("To");
        var otherContact = await api.CreatePersonAsync("Their contact", other.Id);
        await SetOkAsync(api, other.Id, otherContact.Id);

        // Moves into a company that already has a primary contact.
        var mover = await api.CreatePersonAsync("Mover", company.Id);
        await SetOkAsync(api, company.Id, mover.Id);
        var moved = await api.SendOkAsync<PersonDto>(HttpMethod.Put, $"/api/v1/people/{mover.Id}/company", new { companyId = other.Id });
        Assert.False(moved.IsPrimaryContact);
        Assert.Null((await DetailAsync(api, company.Id)).PrimaryContact);
        Assert.Equal(otherContact.Id, (await DetailAsync(api, other.Id)).PrimaryContact?.Id);

        // Leaves.
        var left = await api.SendOkAsync<PersonDto>(HttpMethod.Delete, $"/api/v1/people/{otherContact.Id}/company");
        Assert.False(left.IsPrimaryContact);
        Assert.Null((await DetailAsync(api, other.Id)).PrimaryContact);

        // Is deleted; the place is free for someone else.
        await SetOkAsync(api, other.Id, mover.Id);
        Assert.Equal(HttpStatusCode.NoContent, (await api.SendAsync(HttpMethod.Delete, $"/api/v1/people/{mover.Id}")).StatusCode);
        Assert.Null((await DetailAsync(api, other.Id)).PrimaryContact);
        await using (var db = TestDb.CreateContext(api.AccountId))
        {
            Assert.False((await db.People.IgnoreQueryFilters().SingleAsync(p => p.Id == mover.Id)).IsPrimaryContact);
        }

        await SetOkAsync(api, other.Id, (await api.CreatePersonAsync("Next", other.Id)).Id);
    }

    [Fact]
    public async Task A_person_from_elsewhere_is_rejected_and_nothing_changes()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();
        var current = await api.CreatePersonAsync("Current", company.Id);
        await SetOkAsync(api, company.Id, current.Id);

        var elsewhere = await api.CreatePersonAsync("Elsewhere", (await api.CreateCompanyAsync("Other")).Id);
        var alone = await api.CreatePersonAsync("No company");
        await ProblemAsync(await SetAsync(api, company.Id, elsewhere.Id), HttpStatusCode.UnprocessableEntity, "person_not_in_company");
        await ProblemAsync(await SetAsync(api, company.Id, alone.Id), HttpStatusCode.UnprocessableEntity, "person_not_in_company");
        await ProblemAsync(await SetAsync(api, company.Id, Guid.Empty), HttpStatusCode.UnprocessableEntity, "validation_failed");

        var stranger = await CrmApi.SignUpAsync(factory);
        var theirCompany = await stranger.CreateCompanyAsync();
        var theirs = await stranger.CreatePersonAsync("Theirs", theirCompany.Id);
        await ProblemAsync(await SetAsync(api, company.Id, theirs.Id), HttpStatusCode.NotFound, "not_found");
        await ProblemAsync(await SetAsync(api, theirCompany.Id, theirs.Id), HttpStatusCode.NotFound, "not_found");

        Assert.Equal(current.Id, (await DetailAsync(api, company.Id)).PrimaryContact?.Id);
        Assert.Null((await DetailAsync(stranger, theirCompany.Id)).PrimaryContact);
    }

    [Fact]
    public void The_database_itself_refuses_a_second_primary_contact()
    {
        var account = Account.Create("Test Co");
        var company = Company.Create(account.Id, "Acme");
        TestDb.Seed(account, company, Primary(account.Id, company.Id));

        Assert.Throws<DbUpdateException>(() => TestDb.Seed(Primary(account.Id, company.Id)));

        static Person Primary(Guid accountId, Guid companyId)
        {
            var person = Person.Create(accountId, "Ana", companyId);
            person.MakePrimaryContact();
            return person;
        }
    }

    [Fact]
    public async Task Proposal_url_is_saved_updated_cleared_and_checked()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();

        var deal = await api.CreateDealAsync(companyId: company.Id, extra: new { proposalUrl = " https://docs.example/p/1?v=2 " });
        Assert.Equal("https://docs.example/p/1?v=2", deal.ProposalUrl);

        var updated = await api.SendOkAsync<DealDto>(HttpMethod.Put, $"/api/v1/deals/{deal.Id}", new { title = "Roof", proposalUrl = "http://docs.example/p/2" });
        Assert.Equal("http://docs.example/p/2", updated.ProposalUrl);

        foreach (var url in new[] { "javascript:alert(1)", "file:///C:/proposal.pdf", "data:text/html,x", "docs.example/p", "https://docs.example/" + new string('a', 1000) })
        {
            var create = await api.SendAsync(HttpMethod.Post, "/api/v1/deals", new { title = "Roof", companyId = company.Id, proposalUrl = url });
            var update = await api.SendAsync(HttpMethod.Put, $"/api/v1/deals/{deal.Id}", new { title = "Roof", proposalUrl = url });
            foreach (var response in new[] { create, update })
            {
                var problem = await ProblemAsync(response, HttpStatusCode.UnprocessableEntity, "validation_failed");
                Assert.True(problem.GetProperty("errors").TryGetProperty("proposalUrl", out _));
            }
        }

        Assert.Equal("http://docs.example/p/2", (await api.GetAsync<DealDto>($"/api/v1/deals/{deal.Id}")).ProposalUrl);
        Assert.Null((await api.SendOkAsync<DealDto>(HttpMethod.Put, $"/api/v1/deals/{deal.Id}", new { title = "Roof" })).ProposalUrl);
    }

    private static Task<HttpResponseMessage> SetAsync(CrmApi api, Guid companyId, Guid personId) =>
        api.SendAsync(HttpMethod.Put, $"/api/v1/companies/{companyId}/primary-contact", new { personId });

    private static Task<CompanyDto> SetOkAsync(CrmApi api, Guid companyId, Guid personId) =>
        api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{companyId}/primary-contact", new { personId });

    private static async Task<CompanyDto> DetailAsync(CrmApi api, Guid companyId) =>
        (await api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{companyId}")).Company;
}

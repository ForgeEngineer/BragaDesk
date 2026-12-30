using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Deals;
using BragaDesk.Application.Features.Demo;
using BragaDesk.Application.Features.People;
using BragaDesk.Application.Features.Tasks;
using BragaDesk.Domain.Entities;
using BragaDesk.Infrastructure.Persistence.Repositories;
using BragaDesk.Infrastructure.Places;
using BragaDesk.IntegrationTests.Persistence;
using BragaDesk.IntegrationTests.Postgres;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;

namespace BragaDesk.IntegrationTests.Crm;

public sealed class NextStepTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    [Fact]
    public async Task Next_step_is_the_earliest_open_task_undated_last()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();
        Assert.Null((await StepsAsync(api, company.Id)).Company);

        var undated = await api.CreateTaskAsync("Undated", companyId: company.Id);
        Assert.Equal(new NextStepDto(undated.Id, "Undated", null), (await StepsAsync(api, company.Id)).Company);

        var later = await api.CreateTaskAsync("Later", new DateOnly(2027, 3, 1), companyId: company.Id);
        var sooner = await api.CreateTaskAsync("Sooner", new DateOnly(2027, 2, 1), companyId: company.Id);
        Assert.Equal(new NextStepDto(sooner.Id, "Sooner", new DateOnly(2027, 2, 1)), (await StepsAsync(api, company.Id)).Company);

        // Done and deleted tasks don't count.
        await api.SendOkAsync<TaskDto>(HttpMethod.Post, $"/api/v1/tasks/{sooner.Id}/complete");
        Assert.Equal(later.Id, (await StepsAsync(api, company.Id)).Company?.TaskId);
        await api.SendAsync(HttpMethod.Delete, $"/api/v1/tasks/{later.Id}");
        Assert.Equal(undated.Id, (await StepsAsync(api, company.Id)).Company?.TaskId);
    }

    [Fact]
    public async Task Company_covers_its_people_and_deals_while_person_and_deal_cover_only_their_own()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();
        var person = await api.CreatePersonAsync("Ana", company.Id);
        var deal = await api.CreateDealAsync("Roof", company.Id, person.Id);

        var companyTask = await api.CreateTaskAsync("Company", new DateOnly(2027, 1, 3), companyId: company.Id);
        Assert.Equal((companyTask.Id, null, null), Ids(await StepsAsync(api, company.Id, person.Id, deal.Id)));

        var personTask = await api.CreateTaskAsync("Person", new DateOnly(2027, 1, 2), personId: person.Id);
        Assert.Equal((personTask.Id, personTask.Id, null), Ids(await StepsAsync(api, company.Id, person.Id, deal.Id)));

        var dealTask = await api.CreateTaskAsync("Deal", new DateOnly(2027, 1, 1), dealId: deal.Id);
        Assert.Equal((dealTask.Id, personTask.Id, dealTask.Id), Ids(await StepsAsync(api, company.Id, person.Id, deal.Id)));

        // An edit returns it too, and a person who leaves takes their tasks along.
        var renamed = await api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{company.Id}/status", new { status = 2 });
        Assert.Equal(dealTask.Id, renamed.NextStep?.TaskId);
        await api.SendOkAsync<TaskDto>(HttpMethod.Post, $"/api/v1/tasks/{dealTask.Id}/complete");
        var left = await api.SendOkAsync<PersonDto>(HttpMethod.Delete, $"/api/v1/people/{person.Id}/company");
        Assert.Equal(personTask.Id, left.NextStep?.TaskId);
        Assert.Equal(companyTask.Id, (await StepsAsync(api, company.Id)).Company?.TaskId);
    }

    [Fact]
    public async Task Deals_filter_by_having_a_next_step()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();
        var with = await api.CreateDealAsync("With", company.Id);
        var done = await api.CreateDealAsync("Done", company.Id);
        await api.CreateDealAsync("Without", company.Id);
        await api.CreateTaskAsync("On the company only", companyId: company.Id);
        await api.CreateTaskAsync("Open", dealId: with.Id);
        await api.SendOkAsync<TaskDto>(HttpMethod.Post, $"/api/v1/tasks/{(await api.CreateTaskAsync("Finished", dealId: done.Id)).Id}/complete");

        async Task<string[]> TitlesAsync(string query) =>
            (await api.GetAsync<PagedResult<DealDto>>($"/api/v1/deals?{query}")).Items.Select(d => d.Title).Order().ToArray();
        Assert.Equal(["With"], await TitlesAsync("hasNextStep=true"));
        Assert.Equal(["Done", "Without"], await TitlesAsync("hasNextStep=false"));
        Assert.Equal(["Done", "Without"], await TitlesAsync("hasNextStep=false&open=true"));
        Assert.Equal(3, (await TitlesAsync("")).Length);
    }

    [Fact]
    public async Task Lists_run_the_same_number_of_queries_for_one_row_or_many()
    {
        async Task<int[]> QueriesAsync(int rows)
        {
            var account = Account.Create("Test Co");
            var seed = new List<object> { account };
            for (var i = 0; i < rows; i++)
            {
                var company = Company.Create(account.Id, $"Company {i}");
                var person = Person.Create(account.Id, "Ana", company.Id);
                person.MakePrimaryContact();
                var deal = Deal.Create(account.Id, "Roof", company.Id, person.Id);
                seed.AddRange([company, person, deal, TaskItem.Create(account.Id, "Call", null, company.Id, person.Id, deal.Id)]);
            }

            TestDb.Seed([.. seed]);

            var counter = new QueryCounter();
            var places = new CensusPlaces(DemoMode.Off);
            var tenant = new TestTenant { AccountId = account.Id };
            await using var db = TestDatabase.CreateContext(tenant, counter);
            var paging = new PaginationRequest { PageSize = 100 };
            var companies = await new CompanyRepository(db, tenant, places).GetPagedAsync(new CompanyListFilter(), paging, default);
            var afterCompanies = counter.Count;
            var people = await new PersonRepository(db, tenant, places).GetPagedAsync(new PersonListFilter(), paging, default);
            var afterPeople = counter.Count;
            var deals = await new DealRepository(db, tenant).GetPagedAsync(new DealListFilter(), paging, default);

            Assert.Equal((rows, rows, rows), (companies.Items.Count(c => c.NextStep is not null && c.PrimaryContact is not null),
                people.Items.Count(p => p.NextStep is not null), deals.Items.Count(d => d.NextStep is not null)));
            return [afterCompanies, afterPeople - afterCompanies, counter.Count - afterPeople];
        }

        int[] expected = [6, 5, 3];
        Assert.Equal(expected, await QueriesAsync(1));
        Assert.Equal(expected, await QueriesAsync(40));
    }

    private static (Guid?, Guid?, Guid?) Ids((NextStepDto? Company, NextStepDto? Person, NextStepDto? Deal) steps) =>
        (steps.Company?.TaskId, steps.Person?.TaskId, steps.Deal?.TaskId);

    // Reads each next step from the detail and from the list, which must agree.
    private static async Task<(NextStepDto? Company, NextStepDto? Person, NextStepDto? Deal)> StepsAsync(CrmApi api, Guid companyId, Guid? personId = null, Guid? dealId = null)
    {
        var company = (await api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{companyId}")).Company.NextStep;
        Assert.Equal(company, (await api.GetAsync<PagedResult<CompanyDto>>("/api/v1/companies")).Items.Single(c => c.Id == companyId).NextStep);

        var person = personId is null ? null : (await api.GetAsync<PersonDto>($"/api/v1/people/{personId}")).NextStep;
        Assert.Equal(person, (await api.GetAsync<PagedResult<PersonDto>>("/api/v1/people")).Items.SingleOrDefault(p => p.Id == personId)?.NextStep);

        var deal = dealId is null ? null : (await api.GetAsync<DealDto>($"/api/v1/deals/{dealId}")).NextStep;
        Assert.Equal(deal, (await api.GetAsync<PagedResult<DealDto>>("/api/v1/deals")).Items.SingleOrDefault(d => d.Id == dealId)?.NextStep);
        return (company, person, deal);
    }
}

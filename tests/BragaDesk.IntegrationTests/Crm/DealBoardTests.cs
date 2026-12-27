using System.Net;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Deals;
using BragaDesk.Application.Features.Deals.Queries;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Persistence.Repositories;
using BragaDesk.IntegrationTests.Persistence;
using BragaDesk.IntegrationTests.Postgres;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Crm;

/// <summary>GET /deals/board, and changing who a deal is with.</summary>
public sealed class DealBoardTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    private const string Url = "/api/v1/deals/board";

    [Fact]
    public async Task Columns_have_counts_totals_and_cards_and_never_the_lost_deals()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var stranger = await CrmApi.SignUpAsync(factory);
        await stranger.CreateDealAsync("Theirs", (await stranger.CreateCompanyAsync()).Id, extra: new { value = 1_000_000m });
        var company = await api.CreateCompanyAsync("Acme");
        await api.CreateDealAsync("Roof", company.Id, extra: new { value = 1200.50m });
        await api.CreateDealAsync("Gutters", company.Id, extra: new { value = 300m });
        var quiet = await api.CreateDealAsync("Not priced yet", company.Id);
        await api.CreateTaskAsync("Measure it", dealId: quiet.Id);
        await api.CreateDealAsync("Free check", company.Id, extra: new { value = 0m, stage = DealStage.Meeting });
        var won = await api.CreateDealAsync("Won", company.Id, extra: new { value = 50m });
        await api.SendOkAsync<DealDto>(HttpMethod.Post, $"/api/v1/deals/{won.Id}/won");
        var lost = await api.CreateDealAsync("Lost", company.Id, extra: new { value = 7777m });
        await api.SendOkAsync<DealDto>(HttpMethod.Post, $"/api/v1/deals/{lost.Id}/lost", new { });
        var deleted = await api.CreateDealAsync("Deleted", company.Id, extra: new { value = 8888m });
        await api.SendAsync(HttpMethod.Delete, $"/api/v1/deals/{deleted.Id}");

        var board = await api.GetAsync<DealBoardDto>(Url);

        Assert.Equal(DealBoard.WonWithinDays, board.WonWithinDays);
        Assert.Equal(
            [
                (DealStage.New, 3, 1500.50m, 1), (DealStage.Contacted, 0, 0m, 0), (DealStage.Meeting, 1, 0m, 0),
                (DealStage.ProposalSent, 0, 0m, 0), (DealStage.Won, 1, 50m, 0),
            ],
            board.Columns.Select(c => (c.Stage, c.Count, c.Total, c.WithoutValue)));
        Assert.Equal(1550.50m, board.Columns.Sum(c => c.Total)); // the lost deal's 7,777 is nowhere on the board
        Assert.DoesNotContain(board.Columns.SelectMany(c => c.Deals), d => d.Id == lost.Id || d.Id == deleted.Id);
        Assert.All(board.Columns, c => Assert.Equal((c.Count, false), (c.Deals.Count, c.HasMore)));

        // A card is the same deal the deal endpoint returns: names and next step included.
        var card = board.Columns[0].Deals.Single(d => d.Id == quiet.Id);
        Assert.Equal(await api.GetAsync<DealDto>($"/api/v1/deals/{quiet.Id}"), card);
        Assert.Equal(("Acme", "Measure it"), (card.CompanyName, card.NextStep?.Title));
    }

    [Fact]
    public async Task Cards_that_expire_first_come_first_and_show_more_pages_one_column()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();
        await api.CreateDealAsync("older", company.Id);
        await api.CreateDealAsync("newer", company.Id);
        await api.CreateDealAsync("in March", company.Id, extra: new { expiresOn = "2027-03-01" });
        await api.CreateDealAsync("in January", company.Id, extra: new { expiresOn = "2027-01-01" });
        await api.CreateDealAsync("elsewhere", company.Id, extra: new { stage = DealStage.Contacted });

        var first = (await api.GetAsync<DealBoardDto>($"{Url}?pageSize=3")).Columns[0];
        Assert.Equal(["in January", "in March", "newer"], first.Deals.Select(d => d.Title));
        Assert.Equal((4, true), (first.Count, first.HasMore));

        var more = Assert.Single((await api.GetAsync<DealBoardDto>($"{Url}?stage=1&page=2&pageSize=3")).Columns);
        Assert.Equal(["older"], more.Deals.Select(d => d.Title));
        Assert.Equal((4, false), (more.Count, more.HasMore));
    }

    [Fact]
    public async Task Won_keeps_the_last_30_days_newest_first()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();
        var now = new DateTime(2026, 12, 22, 15, 0, 0, DateTimeKind.Utc);
        try
        {
            foreach (var daysAgo in new[] { 31, 29, 1 })
            {
                var deal = await api.CreateDealAsync($"{daysAgo} days ago", company.Id, extra: new { value = 10m });
                factory.Clock.Set(now.AddDays(-daysAgo));
                await api.SendOkAsync<DealDto>(HttpMethod.Post, $"/api/v1/deals/{deal.Id}/won");
            }

            factory.Clock.Set(now);
            var won = (await api.GetAsync<DealBoardDto>(Url)).Columns[^1];
            Assert.Equal(["1 days ago", "29 days ago"], won.Deals.Select(d => d.Title));
            Assert.Equal((2, 20m), (won.Count, won.Total));
        }
        finally
        {
            factory.Clock.Reset();
        }
    }

    [Fact]
    public async Task The_board_needs_a_signed_in_user_and_a_stage_that_is_on_it()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateBareClient().GetAsync(Url)).StatusCode);
        var api = await CrmApi.SignUpAsync(factory);
        foreach (var stage in new[] { "6", "0", "99" })
        {
            await ProblemAsync(await api.Http.GetAsync($"{Url}?stage={stage}"), HttpStatusCode.UnprocessableEntity, "validation_failed");
        }
    }

    [Fact]
    public async Task The_board_runs_the_same_number_of_queries_for_few_deals_or_many()
    {
        async Task<int> QueriesAsync(int perStage)
        {
            var account = Account.Create("Board");
            var company = Company.Create(account.Id, "Acme");
            var seed = new List<object> { account, company };
            foreach (var stage in DealBoard.Stages)
            {
                for (var i = 0; i < perStage; i++)
                {
                    var deal = Deal.Create(account.Id, "Roof", company.Id, null);
                    if (stage == DealStage.Won)
                    {
                        deal.MarkWon(DateTime.UtcNow);
                    }
                    else
                    {
                        deal.MoveToStage(stage);
                    }

                    seed.AddRange([deal, TaskItem.Create(account.Id, "Call", null, dealId: deal.Id)]);
                }
            }

            TestDb.Seed([.. seed]);
            var counter = new QueryCounter();
            var tenant = new TestTenant { AccountId = account.Id };
            await using var db = TestDatabase.CreateContext(tenant, counter);
            var columns = await new DealRepository(db, tenant).GetBoardAsync(
                DealBoard.Stages, DateTime.UtcNow.AddDays(-1), null, new PaginationRequest { PageSize = 100 }, default);
            Assert.All(columns, c => Assert.Equal(perStage, c.Deals.Count(d => d.NextStep is not null)));
            return counter.Count;
        }

        Assert.Equal((7, 7), (await QueriesAsync(1), await QueriesAsync(30)));
    }

    // ---- Who the deal is with -------------------------------------------------------------------------------------------

    [Fact]
    public async Task Editing_a_deal_can_change_who_it_is_with_and_leaving_both_out_keeps_them()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var acme = await api.CreateCompanyAsync("Acme");
        var other = await api.CreateCompanyAsync("Other");
        var ana = await api.CreatePersonAsync("Ana");
        var deal = await api.CreateDealAsync("Roof", acme.Id);
        Task<DealDto> PutAsync(object body) => api.SendOkAsync<DealDto>(HttpMethod.Put, $"/api/v1/deals/{deal.Id}", body);

        var kept = await PutAsync(new { title = "Roof" });
        Assert.Equal((acme.Id, null), (kept.CompanyId, kept.PersonId));
        var both = await PutAsync(new { title = "Roof", companyId = other.Id, personId = ana.Id });
        Assert.Equal(("Other", "Ana"), (both.CompanyName, both.PersonName));
        var personOnly = await PutAsync(new { title = "Roof", personId = ana.Id });
        Assert.Equal((null, ana.Id), (personOnly.CompanyId, personOnly.PersonId));

        // Closed deals don't stop a person from being deleted; the deal can still be edited afterwards.
        await api.SendOkAsync<DealDto>(HttpMethod.Post, $"/api/v1/deals/{deal.Id}/won");
        await api.SendAsync(HttpMethod.Delete, $"/api/v1/people/{ana.Id}");
        Assert.Equal("Roof, done", (await PutAsync(new { title = "Roof, done", personId = ana.Id })).Title);
    }

    [Fact]
    public async Task Another_accounts_company_or_person_is_a_404_and_changes_nothing()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var stranger = await CrmApi.SignUpAsync(factory);
        var acme = await api.CreateCompanyAsync("Acme");
        var deal = await api.CreateDealAsync("Roof", acme.Id);
        var theirCompany = await stranger.CreateCompanyAsync();
        var theirPerson = await stranger.CreatePersonAsync();

        foreach (var body in new object[]
                 {
                     new { title = "Changed", companyId = theirCompany.Id },
                     new { title = "Changed", companyId = acme.Id, personId = theirPerson.Id },
                 })
        {
            await ProblemAsync(await api.SendAsync(HttpMethod.Put, $"/api/v1/deals/{deal.Id}", body), HttpStatusCode.NotFound, "not_found");
        }

        Assert.Equal(deal, await api.GetAsync<DealDto>($"/api/v1/deals/{deal.Id}"));
    }
}

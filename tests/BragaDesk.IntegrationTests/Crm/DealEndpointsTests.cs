using System.Net;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Deals;
using BragaDesk.Domain.Enums;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Crm;

public sealed class DealEndpointsTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    [Fact]
    public async Task Full_lifecycle_update_stage_won_reopen_lost_delete()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync("Acme");
        var person = await api.CreatePersonAsync("Mike", company.Id);
        var won = new DateTime(2026, 12, 15, 18, 0, 0, DateTimeKind.Utc);

        var deal = await api.CreateDealAsync("New roof", company.Id, person.Id, new { stage = DealStage.Contacted, value = 12500.50m });
        Assert.Equal("Acme", deal.CompanyName);
        Assert.Equal("Mike", deal.PersonName);
        Assert.Equal(DealStage.Contacted, deal.Stage);
        Assert.True(deal.IsOpen);
        Assert.Equal(12500.50m, deal.Value);

        var updated = await api.SendOkAsync<DealDto>(HttpMethod.Put, $"/api/v1/deals/{deal.Id}", new
        {
            title = "New roof + gutters", value = 14000m, expiresOn = new DateOnly(2027, 1, 15), expectedCloseOn = new DateOnly(2027, 1, 31),
        });
        Assert.Equal("New roof + gutters", updated.Title);
        Assert.Equal(new DateOnly(2027, 1, 15), updated.ExpiresOn);

        var moved = await api.SendOkAsync<DealDto>(HttpMethod.Put, $"/api/v1/deals/{deal.Id}/stage", new { stage = DealStage.ProposalSent });
        Assert.Equal(DealStage.ProposalSent, moved.Stage);

        try
        {
            factory.Clock.Set(won);
            var wonDeal = await api.SendOkAsync<DealDto>(HttpMethod.Post, $"/api/v1/deals/{deal.Id}/won");
            Assert.Equal(DealStage.Won, wonDeal.Stage);
            Assert.False(wonDeal.IsOpen);
            Assert.Equal(won, wonDeal.WonUtc);
        }
        finally
        {
            factory.Clock.Reset();
        }

        var closed = await api.SendAsync(HttpMethod.Put, $"/api/v1/deals/{deal.Id}/stage", new { stage = DealStage.Meeting });
        await ProblemAsync(closed, HttpStatusCode.Conflict, "deal_closed");
        await ProblemAsync(await api.SendAsync(HttpMethod.Post, $"/api/v1/deals/{deal.Id}/lost", new { }), HttpStatusCode.Conflict, "deal_closed");

        var reopened = await api.SendOkAsync<DealDto>(HttpMethod.Post, $"/api/v1/deals/{deal.Id}/reopen", new { stage = DealStage.Meeting });
        Assert.Equal(DealStage.Meeting, reopened.Stage);
        Assert.Null(reopened.WonUtc);
        await ProblemAsync(
            await api.SendAsync(HttpMethod.Post, $"/api/v1/deals/{deal.Id}/reopen", new { stage = DealStage.New }),
            HttpStatusCode.Conflict, "deal_not_closed");

        var lost = await api.SendOkAsync<DealDto>(HttpMethod.Post, $"/api/v1/deals/{deal.Id}/lost", new { reason = "Price" });
        Assert.Equal(DealStage.Lost, lost.Stage);
        Assert.Equal("Price", lost.LostReason);

        Assert.Equal(HttpStatusCode.NoContent, (await api.SendAsync(HttpMethod.Delete, $"/api/v1/deals/{deal.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Http.GetAsync($"/api/v1/deals/{deal.Id}")).StatusCode);
    }

    [Fact]
    public async Task Invalid_input_returns_422_and_never_rounds_a_value()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();

        var noLink = await api.Http.PostAsJsonAsync("/api/v1/deals", new { title = "Orphan" });
        var problem = await ProblemAsync(noLink, HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("companyId", out _));

        var threeDecimals = await api.Http.PostAsJsonAsync("/api/v1/deals", new { title = "X", companyId = company.Id, value = 10.005m });
        problem = await ProblemAsync(threeDecimals, HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("value", out _));

        var negative = await api.Http.PostAsJsonAsync("/api/v1/deals", new { title = "X", companyId = company.Id, value = -1m });
        await ProblemAsync(negative, HttpStatusCode.UnprocessableEntity, "validation_failed");

        var createdWon = await api.Http.PostAsJsonAsync("/api/v1/deals", new { title = "X", companyId = company.Id, stage = DealStage.Won });
        problem = await ProblemAsync(createdWon, HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("stage", out _));

        var deal = await api.CreateDealAsync("Ok", company.Id);
        var moveToWon = await api.SendAsync(HttpMethod.Put, $"/api/v1/deals/{deal.Id}/stage", new { stage = DealStage.Won });
        await ProblemAsync(moveToWon, HttpStatusCode.UnprocessableEntity, "validation_failed");

        var page = await api.GetAsync<PagedResult<DealDto>>("/api/v1/deals");
        Assert.Equal(["Ok"], page.Items.Select(d => d.Title));
    }

    [Fact]
    public async Task List_filters_and_sorts_with_missing_values_last()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var acme = await api.CreateCompanyAsync("Acme");
        var mike = await api.CreatePersonAsync("Mike");
        await api.CreateDealAsync("Small", acme.Id, extra: new { value = 500m, expiresOn = new DateOnly(2027, 3, 1) });
        await api.CreateDealAsync("Big", acme.Id, extra: new { value = 90000m, stage = DealStage.Meeting });
        var unknown = await api.CreateDealAsync("No value", personId: mike.Id, extra: new { expiresOn = new DateOnly(2027, 1, 1) });
        var closed = await api.CreateDealAsync("Closed", acme.Id, extra: new { value = 1000m });
        await api.SendOkAsync<DealDto>(HttpMethod.Post, $"/api/v1/deals/{closed.Id}/won");

        Assert.Equal(["Big", "Closed", "Small", "No value"], await TitlesAsync(api, "?sortBy=value&sortDescending=true"));
        Assert.Equal(["Small", "Closed", "Big", "No value"], await TitlesAsync(api, "?sortBy=value"));
        Assert.Equal(["No value", "Small"], (await TitlesAsync(api, "?sortBy=expiresOn")).Take(2));
        Assert.Equal(["Closed", unknown.Title], (await TitlesAsync(api, "")).Take(2));
        Assert.Equal(["Closed"], await TitlesAsync(api, "?open=false"));
        Assert.Equal(3, (await TitlesAsync(api, "?open=true")).Count);
        Assert.Equal(["Big"], await TitlesAsync(api, $"?stage={(int)DealStage.Meeting}"));
        Assert.Equal(["No value"], await TitlesAsync(api, $"?personId={mike.Id}"));
        Assert.Equal(3, (await TitlesAsync(api, $"?companyId={acme.Id}")).Count);
        Assert.Equal(["Small"], await TitlesAsync(api, "?search=sma"));
    }

    private static async Task<IReadOnlyList<string>> TitlesAsync(CrmApi api, string query) =>
        (await api.GetAsync<PagedResult<DealDto>>($"/api/v1/deals{query}")).Items.Select(d => d.Title).ToList();
}

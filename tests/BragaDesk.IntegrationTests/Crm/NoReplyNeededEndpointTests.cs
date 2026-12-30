using System.Net;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Features.Today;
using BragaDesk.Domain.Enums;
using BragaDesk.IntegrationTests.Team;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;
using static BragaDesk.IntegrationTests.Team.TeamWorld;

namespace BragaDesk.IntegrationTests.Crm;

/// <summary>"No reply needed" and its undo over HTTP. The clock moves only when a test moves it.</summary>
public sealed class NoReplyNeededEndpointTests : IClassFixture<BragaDeskApiFactory>
{
    private const string Url = "/api/v1/today/no-reply-needed", UndoUrl = "/api/v1/today/undo-no-reply-needed";
    private static readonly DateTime Now = new(2026, 12, 16, 15, 0, 0, 123, 456, DateTimeKind.Utc);

    private readonly BragaDeskApiFactory factory;

    public NoReplyNeededEndpointTests(BragaDeskApiFactory factory)
    {
        this.factory = factory;
        factory.Clock.Set(Now);
    }

    private static Task<TodayDto> TodayAsync(CrmApi api) => api.GetAsync<TodayDto>("/api/v1/today");

    private static async Task<int> CountAsync(CrmApi api) => (await api.GetAsync<TodayCountDto>("/api/v1/today/count")).Count;

    private static async Task<IReadOnlyList<ActivityDto>> TimelineAsync(CrmApi api, Guid company) =>
        (await api.GetAsync<PagedResult<ActivityDto>>($"/api/v1/companies/{company}/timeline")).Items;

    private static Task<ActivityDto> TheyAsync(CrmApi api, Guid? company = null, Guid? person = null, ActivityType type = ActivityType.Call, int daysAgo = 1) =>
        api.LogAsync(type, ActivityDirection.Inbound, "They got in touch", company, person, occurredUtc: Now.AddDays(-daysAgo));

    private static Task<NoReplyNeededDto> PressAsync(CrmApi api, object body) => api.SendOkAsync<NoReplyNeededDto>(HttpMethod.Post, Url, body);

    private static async Task UndoAsync(CrmApi api, object body) =>
        await api.Http.ExpectAsync(await api.SendAsync(HttpMethod.Post, UndoUrl, body), HttpStatusCode.NoContent);

    [Theory]
    [InlineData(ActivityType.Email)]
    [InlineData(ActivityType.Call)]
    [InlineData(ActivityType.LinkedInMessage)]
    [InlineData(ActivityType.Meeting)]
    public async Task It_leaves_Today_stays_on_the_timeline_and_undo_brings_it_back(ActivityType type)
    {
        var api = await CrmApi.SignUpAsync(factory);
        var acme = await api.CreateCompanyAsync("Acme");
        var ana = await api.CreatePersonAsync("Ana", acme.Id);
        await api.LogAsync(companyId: acme.Id, occurredUtc: Now.AddDays(-20));
        await TheyAsync(api, person: ana.Id, type: type, daysAgo: 12);
        var (before, history) = (await TodayAsync(api), await TimelineAsync(api, acme.Id));
        var reason = Assert.Single(Assert.Single(before.Items).Reasons);
        Assert.Equal(1, await CountAsync(api));

        var done = await PressAsync(api, new { companyId = acme.Id, messageId = reason.LastMessageId });

        var after = await TodayAsync(api);
        Assert.Equal((0, before.Week), (after.Total, after.Week)); // and no "No reply in 20 days"
        Assert.Equal(0, await CountAsync(api));
        var marked = await TimelineAsync(api, acme.Id);
        Assert.Equal(done.DoneUtc, marked[0].NoReplyNeededUtc);
        Assert.NotNull(marked[0].NoReplyNeededByUserId);
        Assert.Equal(history, marked.Select(a => a with { NoReplyNeededUtc = null, NoReplyNeededByUserId = null })); // nothing else

        await UndoAsync(api, new { companyId = acme.Id, doneUtc = done.DoneUtc });
        Assert.Equal(history, await TimelineAsync(api, acme.Id));
        Assert.Equal(reason, Assert.Single((await TodayAsync(api)).Items).Reasons[0]);
    }

    [Fact]
    public async Task A_message_saved_meanwhile_still_shows_and_the_other_reasons_stay()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var acme = await api.CreateCompanyAsync("Acme");
        await api.CreateTaskAsync("Send photos", DateOnly.FromDateTime(Now), acme.Id);
        await TheyAsync(api, acme.Id);
        var shown = (await TodayAsync(api)).Items[0].Reasons[0].LastMessageId;
        factory.Clock.Set(Now.AddMinutes(1));
        await TheyAsync(api, acme.Id, daysAgo: 0);

        await PressAsync(api, new { companyId = acme.Id, messageId = shown });
        Assert.Equal([TodayReason.Replied, TodayReason.TaskDueToday], (await TodayAsync(api)).Items[0].Reasons.Select(r => r.Reason));
        await PressAsync(api, new { companyId = acme.Id, messageId = (await TodayAsync(api)).Items[0].Reasons[0].LastMessageId });
        Assert.Equal([TodayReason.TaskDueToday], (await TodayAsync(api)).Items[0].Reasons.Select(r => r.Reason));
    }

    [Fact]
    public async Task Twice_gives_the_same_answer_and_an_old_undo_does_nothing_to_a_new_press()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var mike = await api.CreatePersonAsync("Mike");
        var body = new { personId = mike.Id, messageId = (await TheyAsync(api, person: mike.Id)).Id };

        var first = await PressAsync(api, body);
        factory.Clock.Set(Now.AddMinutes(1));
        Assert.Equal(first, await PressAsync(api, body)); // the other window

        await UndoAsync(api, new { personId = mike.Id, doneUtc = first.DoneUtc });
        await UndoAsync(api, new { personId = mike.Id, doneUtc = first.DoneUtc });
        Assert.Equal(1, await CountAsync(api));

        var second = await PressAsync(api, body);
        Assert.NotEqual(first, second);
        await UndoAsync(api, new { personId = mike.Id, doneUtc = first.DoneUtc });
        Assert.Equal(0, await CountAsync(api));
    }

    [Fact]
    public async Task Pressed_in_many_windows_at_once_it_is_done_once()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var acme = await api.CreateCompanyAsync("Acme");
        var body = new { companyId = acme.Id, messageId = (await TheyAsync(api, acme.Id)).Id };
        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => PressAsync(api, body)));
        Assert.Single(answers.Distinct());
        await UndoAsync(api, new { companyId = acme.Id, doneUtc = answers[0].DoneUtc });
        Assert.Equal(1, await CountAsync(api));
    }

    [Fact]
    public async Task After_an_answer_there_is_nothing_to_mark()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var acme = await api.CreateCompanyAsync("Acme");
        var message = await TheyAsync(api, acme.Id);
        await api.LogAsync(companyId: acme.Id, occurredUtc: Now);
        Assert.Null((await PressAsync(api, new { companyId = acme.Id, messageId = message.Id })).DoneUtc);
        Assert.All(await TimelineAsync(api, acme.Id), a => Assert.Null(a.NoReplyNeededUtc));
    }

    [Fact]
    public async Task What_is_asked_has_to_make_sense()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var (acme, birch, mike) = (await api.CreateCompanyAsync("Acme"), await api.CreateCompanyAsync("Birch"), await api.CreatePersonAsync("Mike"));
        var message = await TheyAsync(api, acme.Id);
        foreach (var (url, body) in new (string, object)[]
        {
            (Url, new { messageId = message.Id }), (Url, new { companyId = acme.Id, personId = mike.Id, messageId = message.Id }), (Url, new { companyId = acme.Id }),
            (UndoUrl, new { doneUtc = Now }), (UndoUrl, new { companyId = acme.Id }),
        })
        {
            await ProblemAsync(await api.SendAsync(HttpMethod.Post, url, body), HttpStatusCode.UnprocessableEntity, "validation_failed");
        }

        await ProblemAsync(await api.SendAsync(HttpMethod.Post, Url, new { companyId = birch.Id, messageId = message.Id }), HttpStatusCode.NotFound, "not_found");
        Assert.Equal(1, await CountAsync(api));
    }

    [Fact]
    public async Task Another_account_can_neither_press_nor_undo()
    {
        var (me, them) = (await CrmApi.SignUpAsync(factory), await CrmApi.SignUpAsync(factory));
        var (mine, theirs) = (await me.CreateCompanyAsync("Mine"), await them.CreateCompanyAsync("Theirs"));
        var message = await TheyAsync(them, theirs.Id);
        await ProblemAsync(await me.SendAsync(HttpMethod.Post, Url, new { companyId = theirs.Id, messageId = message.Id }), HttpStatusCode.NotFound, "not_found");
        await ProblemAsync(await me.SendAsync(HttpMethod.Post, Url, new { companyId = mine.Id, messageId = message.Id }), HttpStatusCode.NotFound, "not_found");
        Assert.Equal(1, await CountAsync(them));

        var done = await PressAsync(them, new { companyId = theirs.Id, messageId = message.Id });
        await ProblemAsync(await me.SendAsync(HttpMethod.Post, UndoUrl, new { companyId = theirs.Id, doneUtc = done.DoneUtc }), HttpStatusCode.NotFound, "not_found");
        await UndoAsync(me, new { companyId = mine.Id, doneUtc = done.DoneUtc });
        Assert.Equal(0, await CountAsync(them));
    }

    [Fact]
    public async Task In_a_team_a_member_may_and_it_counts_for_everybody_with_their_name()
    {
        var (sam, ana) = await TeamAsync(factory);
        var acme = await sam.Api.CreateCompanyAsync("Acme");
        var message = await TheyAsync(sam.Api, acme.Id);
        await ana.Api.Http.ExpectAsync(await ana.Api.SendAsync(HttpMethod.Put, "/api/v1/today/view", new { everybody = true }), HttpStatusCode.NoContent);
        Assert.Equal((1, 1), (await CountAsync(sam.Api), await CountAsync(ana.Api)));

        var body = new { companyId = acme.Id, messageId = message.Id };
        var done = await PressAsync(ana.Api, body);
        Assert.Equal((0, 0), (await CountAsync(sam.Api), await CountAsync(ana.Api)));
        Assert.Equal(ana.Id, (await TimelineAsync(sam.Api, acme.Id))[0].NoReplyNeededByUserId);

        // Sam's page was old: nothing changes, and what Ana did is not Sam's to undo.
        Assert.Null((await PressAsync(sam.Api, body)).DoneUtc);
        await UndoAsync(sam.Api, new { companyId = acme.Id, doneUtc = done.DoneUtc });
        Assert.Equal(0, await CountAsync(sam.Api));
        await UndoAsync(ana.Api, new { companyId = acme.Id, doneUtc = done.DoneUtc });
        Assert.Equal((1, 1), (await CountAsync(sam.Api), await CountAsync(ana.Api)));
    }
}

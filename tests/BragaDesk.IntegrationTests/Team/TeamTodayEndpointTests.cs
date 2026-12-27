using System.Net;
using System.Text.Json;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Today;
using BragaDesk.Domain.Enums;
using BragaDesk.IntegrationTests.Crm;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;
using static BragaDesk.IntegrationTests.Team.TeamWorld;

namespace BragaDesk.IntegrationTests.Team;

/// <summary>Today for a team, over HTTP; and what the AI may see and decide.</summary>
public sealed class TeamTodayEndpointTests : IClassFixture<BragaDeskApiFactory>
{
    private readonly BragaDeskApiFactory _factory;

    public TeamTodayEndpointTests(BragaDeskApiFactory factory)
    {
        _factory = factory;
        factory.Clock.Set(new DateTime(2026, 12, 23, 15, 0, 0, DateTimeKind.Utc)); // a Wednesday
    }

    private static readonly DateOnly Wednesday = new(2026, 12, 23);

    private static Task<TodayDto> TodayAsync(Member who) => who.Api.GetAsync<TodayDto>("/api/v1/today");

    private static async Task<int> CountAsync(Member who) => (await who.Api.GetAsync<TodayCountDto>("/api/v1/today/count")).Count;

    private static async Task ShowAsync(Member who, bool everybody) =>
        await who.Api.Http.ExpectAsync(await who.Api.SendAsync(HttpMethod.Put, "/api/v1/today/view", new { everybody }), HttpStatusCode.NoContent);

    [Fact]
    public async Task A_task_given_to_Ana_is_in_her_Today_and_not_in_Sams()
    {
        var (sam, ana) = await TeamAsync(_factory);
        var company = await sam.Api.CreateCompanyAsync("Cobblewick");
        var task = await sam.Api.CreateTaskAsync("Measure the roof", Wednesday, company.Id);
        Assert.Equal((1, 0), ((await TodayAsync(sam)).Total, (await TodayAsync(ana)).Total));

        await sam.Api.SendOkAsync<JsonElement>(HttpMethod.Put, $"/api/v1/tasks/{task.Id}/assigned-to", new { userId = ana.Id });
        Assert.Equal((0, 1), ((await TodayAsync(sam)).Total, (await TodayAsync(ana)).Total));
        Assert.Equal((0, 1), (await CountAsync(sam), await CountAsync(ana)));

        await ShowAsync(sam, everybody: true);
        var everybody = await TodayAsync(sam);
        Assert.True(everybody.ShowsEverybody);
        Assert.Equal("“Measure the roof” is due today, for Ana", Assert.Single(everybody.Items).Reasons[0].Text);
        Assert.Equal(1, await CountAsync(sam));
        Assert.False((await TodayAsync(ana)).ShowsEverybody); // each their own choice
        await ShowAsync(sam, everybody: false);
        Assert.Equal(0, (await TodayAsync(sam)).Total);
    }

    [Fact]
    public async Task New_people_come_only_from_companies_nobody_is_in_charge_of()
    {
        var (sam, ana) = await TeamAsync(_factory);
        await sam.Api.CreateCompanyAsync("Free");
        var taken = await sam.Api.CreateCompanyAsync("Taken");
        await sam.Api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{taken.Id}/in-charge", new { userId = ana.Id });
        foreach (var who in new[] { sam, ana })
        {
            Assert.Equal(["Free"], (await TodayAsync(who)).NewContacts!.Companies.Select(c => c.Name));
        }
    }

    [Fact]
    public async Task What_Sam_puts_off_stays_on_Anas_list()
    {
        var (sam, ana) = await TeamAsync(_factory);
        var company = await sam.Api.CreateCompanyAsync("Cobblewick");
        await sam.Api.CreateDealAsync(companyId: company.Id);
        var body = new { companyId = company.Id, untilOn = Wednesday.AddDays(3), reason = (await TodayAsync(sam)).Items[0].Reasons[0].Reason };
        var put = await sam.Api.SendAsync(HttpMethod.Post, "/api/v1/today/snooze", body);
        Assert.True(put.IsSuccessStatusCode, await put.Content.ReadAsStringAsync());
        Assert.Equal((0, 1), ((await TodayAsync(sam)).Total, (await TodayAsync(ana)).Total));
        put = await ana.Api.SendAsync(HttpMethod.Post, "/api/v1/today/snooze", body); // the same company, her own
        Assert.True(put.IsSuccessStatusCode, await put.Content.ReadAsStringAsync());
        Assert.Equal(0, (await TodayAsync(ana)).Total);
    }

    // ---- AI ----

    [Fact]
    public async Task The_AI_never_reads_a_teammates_name_and_gives_nothing_to_anybody()
    {
        var (sam, ana) = await TeamAsync(_factory);
        await CaptureEndpointsTests.SettingsAsync(sam.Api, new { aiEnabled = true });
        var mike = await sam.Api.CreatePersonAsync("Mike Johnson");
        _factory.Ai.Script(CaptureEndpointsTests.Answer(value: "", tasks: [new { title = "Ask a colleague to send the quote", dueWords = "by Friday" }]));

        var proposal = await sam.Api.SendOkAsync<JsonElement>(
            HttpMethod.Post, "/api/v1/capture/propose", new { text = "Talked to Mike, wants the roof repair. Ana will send the quote by Friday" });

        var sent = Assert.Single(_factory.Ai.Calls).Request.Input;
        Assert.DoesNotContain("Ana ", sent);
        Assert.Contains("a colleague will send the quote", sent);
        Assert.Equal([ana.Id], proposal.GetProperty("teammates").EnumerateArray().Select(t => t.GetGuid()));
        Assert.Equal("Ask Ana to send the quote", proposal.GetProperty("reading").GetProperty("tasks")[0].GetProperty("title").GetString());

        // Nobody chosen: it is Sam's. Chosen: Ana's.
        foreach (var (chosen, whose) in new[] { ((Guid?)null, sam.Id), (ana.Id, ana.Id) })
        {
            var saved = await sam.Api.Http.PostAsJsonAsync("/api/v1/capture/confirm", new
            {
                contact = new { personId = mike.Id }, tasks = new[] { new { title = "Send the quote", assignedToUserId = chosen } },
            });
            Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync());
            var id = (await saved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("taskIds")[0].GetGuid();
            Assert.Equal(whose, (await sam.Api.GetAsync<JsonElement>($"/api/v1/tasks/{id}")).GetProperty("assignedToUserId").GetGuid());
        }
    }

    [Fact]
    public async Task Confirm_puts_a_teammate_in_charge_only_when_chosen_and_only_from_this_account()
    {
        var (sam, ana) = await TeamAsync(_factory);
        var stranger = await SamAsync(_factory, "Other Co");
        var company = await sam.Api.CreateCompanyAsync("Cobblewick");
        object Body(Guid user) => new
        {
            contact = new { companyId = company.Id }, activity = new { type = 1, direction = 1, summary = "Ana takes over" }, inCharge = new { userId = user },
        };

        await ProblemAsync(await sam.Api.Http.PostAsJsonAsync("/api/v1/capture/confirm", Body(stranger.Id)), HttpStatusCode.NotFound, "not_found");
        Assert.Equal(0, (await sam.Api.GetAsync<JsonElement>("/api/v1/activities")).GetProperty("totalCount").GetInt32()); // nothing at all
        Assert.True((await sam.Api.Http.PostAsJsonAsync("/api/v1/capture/confirm", Body(ana.Id))).IsSuccessStatusCode);
        Assert.Equal(ana.Id, (await sam.Api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{company.Id}")).Company.InChargeUserId);
    }

    [Fact]
    public async Task A_draft_never_tells_the_AI_a_teammates_name()
    {
        var (sam, ana) = await TeamAsync(_factory);
        await CaptureEndpointsTests.SettingsAsync(sam.Api, new { aiEnabled = true });
        var odette = await sam.Api.CreatePersonAsync("Odette Fenwick");
        await ana.Api.LogAsync(summary: "Ana promised the plan", personId: odette.Id);
        await sam.Api.LogAsync(ActivityType.Call, ActivityDirection.Outbound, "Asked again", personId: odette.Id);
        var template = await sam.Api.PostAsync<JsonElement>("/api/v1/templates", new { name = "Again", channel = 1, subject = "Hello", body = "Hi {FirstName}" });
        _factory.Ai.Script("nonsense", "nonsense");

        await sam.Api.SendOkAsync<JsonElement>(
            HttpMethod.Post, $"/api/v1/templates/{template.GetProperty("id").GetGuid()}/draft", new { personId = odette.Id, instruction = "Ana sends the plan" });

        var sent = _factory.Ai.Calls.First().Request.Input;
        Assert.DoesNotContain("Ana", sent);
        Assert.Contains("a colleague contacted them. a colleague promised the plan", sent);
        Assert.Contains("I contacted them. Asked again", sent);
    }
}

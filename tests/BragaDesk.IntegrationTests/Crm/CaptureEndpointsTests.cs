using System.Net;
using System.Text.Json;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Features.Ai;
using BragaDesk.Application.Features.Capture;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Deals;
using BragaDesk.Application.Features.People;
using BragaDesk.Application.Features.Tasks;
using BragaDesk.Domain.Ai;
using BragaDesk.Domain.Capture;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Crm;

/// <summary>"What happened?": propose saves nothing, confirm saves everything or nothing, and the AI is kept on its leash.</summary>
public sealed class CaptureEndpointsTests : IClassFixture<BragaDeskApiFactory>
{
    private const string Propose = "/api/v1/capture/propose";
    private const string Confirm = "/api/v1/capture/confirm";
    private const string Text = "Talked to Mike, wants the roof repair, quote by Friday, budget around $4,800";

    private readonly BragaDeskApiFactory _factory;

    public CaptureEndpointsTests(BragaDeskApiFactory factory)
    {
        _factory = factory;
        factory.Clock.Set(new DateTime(2026, 12, 23, 15, 0, 0, DateTimeKind.Utc)); // a Wednesday
    }

    internal static string Answer(
        string person = "Mike", string company = "", string[]? others = null, string value = "$4,800", object[]? tasks = null, string phone = "", bool stop = false) =>
        JsonSerializer.Serialize(new
        {
            personName = person, companyName = company, otherCustomers = others ?? [], activityType = "call", direction = "outbound", whenWords = "",
            tasks = tasks ?? [new { title = "Send quote", dueWords = "by Friday" }],
            dealAction = "new", dealTitle = "Roof repair", dealValueWords = value, dealStage = "none", quoteExpiryWords = "",
            newPhone = phone, newEmail = "", asksNoContact = stop,
        });

    internal static async Task<CrmApi> SignUpWithAiAsync(BragaDeskApiFactory factory, object? more = null)
    {
        var api = await CrmApi.SignUpAsync(factory);
        await SettingsAsync(api, new { aiEnabled = true });
        if (more is not null)
        {
            await SettingsAsync(api, more);
        }

        return api;
    }

    internal static async Task SettingsAsync(CrmApi api, object values)
    {
        var body = new Dictionary<string, object?> { ["timeZoneId"] = "America/New_York", ["followUpCadenceDays"] = 7, ["followUpMaxAttempts"] = 3, ["staleDealDays"] = 14 };
        foreach (var property in values.GetType().GetProperties())
        {
            body[property.Name] = property.GetValue(values);
        }

        await api.Http.ExpectAsync(await api.SendAsync(HttpMethod.Put, "/api/v1/account/settings", body), HttpStatusCode.OK);
    }

    private Task<int[]> CountsAsync(Guid accountId) => _factory.QueryDbAsync(async db => new[]
    {
        await db.Companies.IgnoreQueryFilters().CountAsync(x => x.AccountId == accountId),
        await db.People.IgnoreQueryFilters().CountAsync(x => x.AccountId == accountId),
        await db.Deals.IgnoreQueryFilters().CountAsync(x => x.AccountId == accountId),
        await db.Activities.IgnoreQueryFilters().CountAsync(x => x.AccountId == accountId),
        await db.Tasks.IgnoreQueryFilters().CountAsync(x => x.AccountId == accountId),
    });

    private Task<List<AiUsage>> UsageAsync(Guid accountId) => _factory.QueryDbAsync(db =>
        db.AiUsages.IgnoreQueryFilters().Where(u => u.AccountId == accountId).OrderBy(u => u.OccurredUtc).ThenBy(u => u.Id).ToListAsync());

    // ---- Propose ----

    [Fact]
    public async Task Propose_reads_the_example_and_saves_nothing_but_the_cost()
    {
        var api = await SignUpWithAiAsync(_factory);
        var acme = await api.CreateCompanyAsync("Acme Roofing");
        var mike = await api.CreatePersonAsync("Mike Johnson", acme.Id);
        var before = await CountsAsync(api.AccountId);
        _factory.Ai.Script(Answer());

        var proposal = await api.SendOkAsync<CaptureProposalDto>(HttpMethod.Post, Propose, new { text = Text });

        Assert.Equal(before, await CountsAsync(api.AccountId));
        Assert.Equal(ContactState.Found, proposal.Contact!.State);
        Assert.Equal(new ContactOption(mike.Id, acme.Id, "Mike Johnson", "Acme Roofing", false), Assert.Single(proposal.Contact.Options));
        Assert.Equal(new DateOnly(2026, 12, 25), Assert.Single(proposal.Reading!.Tasks).Due.On);
        Assert.Equal(4800m, proposal.Reading.Deal!.Value);

        var (model, request) = Assert.Single(_factory.Ai.Calls);
        Assert.Equal("claude-haiku-5-5", model);
        Assert.Equal(JsonSerializer.Serialize(new { text = Text }), request.Input);

        var usage = Assert.Single(await UsageAsync(api.AccountId));
        Assert.Equal((AiFeature.Capture, true, 1_000L, 200L, 0.0002m), (usage.Feature, usage.Succeeded, usage.InputTokens, usage.OutputTokens, usage.CostUsd));
        Assert.Equal(0.0002m, (await api.GetAsync<AiStatusDto>("/api/v1/ai/status")).UsedThisMonthUsd);
    }

    [Fact]
    public async Task Another_accounts_contacts_are_never_matched_nor_sent()
    {
        var other = await CrmApi.SignUpAsync(_factory);
        var theirs = await other.CreatePersonAsync("Mike Secretname", (await other.CreateCompanyAsync("Hidden Co")).Id);
        var api = await SignUpWithAiAsync(_factory);
        await api.CreatePersonAsync("Zoe Mineonly");
        _factory.Ai.Script(Answer());

        var proposal = await api.SendOkAsync<CaptureProposalDto>(HttpMethod.Post, Propose, new { text = Text });
        Assert.Equal(ContactState.New, proposal.Contact!.State);
        Assert.Empty(proposal.Contact.Options);

        // Not even my own contact list leaves the app. Written out by hand: a tuple serializes to {}, and then nothing is ever found.
        var sent = string.Join('\n', _factory.Ai.Calls.Select(c => $"{c.Model} {JsonSerializer.Serialize(c.Request)}"));
        Assert.Contains(Text, sent);
        Assert.DoesNotContain("Mineonly", sent);
        Assert.DoesNotContain("Secretname", sent);

        // A foreign contact on the page: 404, before anything is paid for.
        _factory.Ai.Script();
        await ProblemAsync(await api.Http.PostAsJsonAsync(Propose, new { text = Text, personId = theirs.Id }), HttpStatusCode.NotFound, "not_found");
        await ProblemAsync(await api.Http.PostAsJsonAsync(Propose, new { text = Text, companyId = theirs.CompanyId }), HttpStatusCode.NotFound, "not_found");
        Assert.Empty(_factory.Ai.Calls);
    }

    [Fact]
    public async Task Two_Mikes_are_a_question_and_a_chosen_company_settles_it()
    {
        var api = await SignUpWithAiAsync(_factory);
        var acme = await api.CreateCompanyAsync("Acme");
        await api.CreatePersonAsync("Mike Johnson", acme.Id);
        await api.CreatePersonAsync("Mike Stone");
        _factory.Ai.Script(Answer(), Answer(company: "Beta"));

        Assert.Equal(ContactState.Choose, (await api.SendOkAsync<CaptureProposalDto>(HttpMethod.Post, Propose, new { text = Text })).Contact!.State);
        var there = (await api.SendOkAsync<CaptureProposalDto>(HttpMethod.Post, Propose, new { text = Text + " for Beta", companyId = acme.Id })).Contact!;
        Assert.Equal((ContactState.Found, "Mike Johnson", "Beta"), (there.State, there.Options[0].PersonName, there.Mentions));
    }

    [Fact]
    public async Task More_than_one_company_is_not_proposed()
    {
        var api = await SignUpWithAiAsync(_factory);
        _factory.Ai.Script(Answer("Ana", "Acme", ["Beta"]));
        var proposal = await api.SendOkAsync<CaptureProposalDto>(HttpMethod.Post, Propose, new { text = "Talked to Ana at Acme, then Joe at Beta" });
        Assert.Equal(["Acme", "Beta"], proposal.OtherCustomers);
        Assert.Null(proposal.Reading);
    }

    [Fact]
    public async Task An_invalid_answer_is_repaired_once_and_then_fails_cleanly()
    {
        var api = await SignUpWithAiAsync(_factory);
        _factory.Ai.Script("nonsense", Answer());
        await api.SendOkAsync<CaptureProposalDto>(HttpMethod.Post, Propose, new { text = Text });
        Assert.Equal([false, true], (await UsageAsync(api.AccountId)).Select(u => u.Succeeded));

        _factory.Ai.Script("nonsense", "{}", Answer());
        await ProblemAsync(await api.Http.PostAsJsonAsync(Propose, new { text = Text }), HttpStatusCode.ServiceUnavailable, "ai_failed");
        Assert.Equal(2, _factory.Ai.Calls.Count);

        _factory.Ai.Fail(AiOutcome.TimedOut);
        await ProblemAsync(await api.Http.PostAsJsonAsync(Propose, new { text = Text }), HttpStatusCode.ServiceUnavailable, "ai_failed");
        var last = (await UsageAsync(api.AccountId))[^1];
        Assert.True(last is { IsEstimate: true, Succeeded: false, CostUsd: > 0 });
    }

    // ---- Off, caps, rate limit ----

    [Fact]
    public async Task Off_not_set_up_and_at_a_cap_no_call_is_made()
    {
        var api = await CrmApi.SignUpAsync(_factory);
        _factory.Ai.Script();
        await ProblemAsync(await api.Http.PostAsJsonAsync(Propose, new { text = Text }), HttpStatusCode.Conflict, "ai_off");
        Assert.Equal(AiState.Off, (await api.GetAsync<AiStatusDto>("/api/v1/ai/status")).State);

        await SettingsAsync(api, new { aiEnabled = true, aiDailyCapUsd = 0.05, aiMonthlyCapUsd = 0.10 });
        await _factory.SeedAsync(Spent(api.AccountId, 0.04m, _factory.Clock.UtcNow));
        var status = await api.GetAsync<AiStatusDto>("/api/v1/ai/status");
        Assert.Equal((AiState.On, true, 0.04m), (status.State, status.IsNearCap, status.UsedTodayUsd));

        await _factory.SeedAsync(Spent(api.AccountId, 0.01m, _factory.Clock.UtcNow));
        await ProblemAsync(await api.Http.PostAsJsonAsync(Propose, new { text = Text }), HttpStatusCode.Conflict, "ai_daily_cap");

        // Yesterday's cost (23:59 in New York) counts for the month only.
        await _factory.SeedAsync(Spent(api.AccountId, 0.05m, new DateTime(2026, 12, 23, 4, 59, 0, DateTimeKind.Utc)));
        await ProblemAsync(await api.Http.PostAsJsonAsync(Propose, new { text = Text }), HttpStatusCode.Conflict, "ai_monthly_cap");
        Assert.Empty(_factory.Ai.Calls);

        // Everything else works, and next month starts again.
        await api.CreateCompanyAsync("Still works");
        _factory.Clock.Set(new DateTime(2027, 1, 1, 5, 0, 0, DateTimeKind.Utc));
        Assert.Equal((AiState.On, 0m), ((await api.GetAsync<AiStatusDto>("/api/v1/ai/status")).State, (await api.GetAsync<AiStatusDto>("/api/v1/ai/status")).UsedThisMonthUsd));

        using var noKey = _factory.WithWebHostBuilder(b => b.UseSetting("Anthropic:ApiKey", ""));
        var client = noKey.CreateClient();
        client.DefaultRequestHeaders.Authorization = api.Http.DefaultRequestHeaders.Authorization;
        await ProblemAsync(await client.PostAsJsonAsync(Propose, new { text = Text }), HttpStatusCode.Conflict, "ai_not_set_up");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/today")).StatusCode);
    }

    [Fact]
    public async Task The_rate_limit_is_per_user()
    {
        var (first, second) = (await SignUpWithAiAsync(_factory), await SignUpWithAiAsync(_factory));
        using var limited = _factory.WithWebHostBuilder(b => b.UseSetting("RateLimiting:AiPermitLimit", "2"));
        var client = limited.CreateClient();
        async Task<HttpResponseMessage> AskAs(CrmApi who)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Propose) { Content = JsonContent.Create(new { text = "" }) };
            request.Headers.Authorization = who.Http.DefaultRequestHeaders.Authorization;
            return await client.SendAsync(request);
        }

        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await AskAs(first)).StatusCode);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await AskAs(first)).StatusCode);
        await ProblemAsync(await AskAs(first), HttpStatusCode.TooManyRequests, "rate_limited");
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await AskAs(second)).StatusCode);
    }

    private static AiUsage Spent(Guid accountId, decimal cost, DateTime at) =>
        AiUsage.Create(accountId, AiFeature.Draft, "claude-sonnet-5-6", AiOutcome.Answered, new AiTokens(1, 1), cost, false, at);

    // ---- Confirm ----

    [Fact]
    public async Task Confirm_saves_everything_for_a_new_person_at_a_new_company()
    {
        var api = await CrmApi.SignUpAsync(_factory); // the AI is off: confirming never needs it
        _factory.Ai.Script();
        var saved = await api.SendOkAsync<CaptureSavedDto>(HttpMethod.Post, Confirm, new
        {
            contact = new { newPersonName = "Mike Johnson", newCompanyName = "Acme Roofing" },
            activity = new { type = 1, direction = 1, summary = Text, occurredOn = "2026-12-22" },
            tasks = new object[] { new { title = "Send quote", dueOn = "2026-12-25" }, new { title = "Call back" } },
            deal = new { title = "Roof repair", value = 4800, expiresOn = "2027-01-31" },
            phone = "704-555-0142",
        });
        Assert.Empty(_factory.Ai.Calls);

        var person = await api.GetAsync<PersonDto>($"/api/v1/people/{saved.PersonId}");
        Assert.Equal(("Mike Johnson", saved.CompanyId, "704-555-0142"), (person.Name, person.CompanyId, person.Phone));
        Assert.Equal("Acme Roofing", (await api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{saved.CompanyId}")).Company.Name);
        var deal = await api.GetAsync<DealDto>($"/api/v1/deals/{saved.DealId}");
        Assert.Equal((4800m, DealStage.New, saved.CompanyId, saved.PersonId), (deal.Value, deal.Stage, deal.CompanyId, deal.PersonId));
        var activity = Assert.Single((await api.GetAsync<PagedResult<ActivityDto>>("/api/v1/activities")).Items);
        Assert.Equal((Text, saved.DealId, new DateTime(2026, 12, 22, 17, 0, 0, DateTimeKind.Utc)), (activity.Summary, activity.DealId, activity.OccurredUtc));
        Assert.Equal(2, (await api.GetAsync<PagedResult<TaskDto>>($"/api/v1/tasks?dealId={saved.DealId}")).TotalCount);
    }

    [Fact]
    public async Task Confirm_changes_an_open_deal_and_keeps_what_was_not_said()
    {
        var api = await CrmApi.SignUpAsync(_factory);
        var acme = await api.CreateCompanyAsync("Acme", new { website = "acme.example", phone = "704-555-0100", email = "office@acme.example" });
        var deal = await api.CreateDealAsync("Roof repair", acme.Id, extra: new { value = 4000, expiresOn = "2027-01-15" });

        await api.SendOkAsync<CaptureSavedDto>(HttpMethod.Post, Confirm, new { contact = new { companyId = acme.Id }, deal = new { id = deal.Id, value = 4800, changeValue = true, stage = 4 }, phone = "704-555-0142" });
        var changed = await api.GetAsync<DealDto>($"/api/v1/deals/{deal.Id}");
        Assert.Equal(("Roof repair", 4800m, new DateOnly(2027, 1, 15), DealStage.ProposalSent), (changed.Title, changed.Value, changed.ExpiresOn, changed.Stage));
        var company = (await api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{acme.Id}")).Company;
        Assert.Equal(("704-555-0142", "office@acme.example", "acme.example"), (company.Phone, company.Email, company.Website));

        await api.SendOkAsync<CaptureSavedDto>(HttpMethod.Post, Confirm, new { contact = new { companyId = acme.Id }, deal = new { id = deal.Id, stage = 5 } });
        Assert.Equal(DealStage.Won, (await api.GetAsync<DealDto>($"/api/v1/deals/{deal.Id}")).Stage);

        // The normal rule for a closed deal applies here too.
        await ProblemAsync(await api.Http.PostAsJsonAsync(Confirm, new { contact = new { companyId = acme.Id }, deal = new { id = deal.Id, stage = 3 } }), HttpStatusCode.Conflict, "deal_closed");
    }

    [Fact]
    public async Task Another_value_for_a_deal_needs_its_own_tick()
    {
        var api = await CrmApi.SignUpAsync(_factory);
        var acme = await api.CreateCompanyAsync("Acme");
        var deal = await api.CreateDealAsync("Roof repair", acme.Id, extra: new { value = 9500 });
        var contact = new { companyId = acme.Id };
        var before = await CountsAsync(api.AccountId);

        var problem = await ProblemAsync(await api.Http.PostAsJsonAsync(Confirm, new
        {
            contact, activity = new { type = 1, direction = 2, summary = "The $2,000 deposit is paid" }, deal = new { id = deal.Id, value = 2000, stage = 4 },
        }), HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("deal.value", out _));
        var same = await api.GetAsync<DealDto>($"/api/v1/deals/{deal.Id}");
        Assert.Equal((9500m, DealStage.New), (same.Value, same.Stage));
        Assert.Equal(before, await CountsAsync(api.AccountId));

        // The same value again is no change, and neither is none.
        await api.SendOkAsync<CaptureSavedDto>(HttpMethod.Post, Confirm, new { contact, deal = new { id = deal.Id, value = 9500, stage = 4 } });
        await api.SendOkAsync<CaptureSavedDto>(HttpMethod.Post, Confirm, new { contact, deal = new { id = deal.Id, value = 8000, changeValue = true } });
        Assert.Equal(8000m, (await api.GetAsync<DealDto>($"/api/v1/deals/{deal.Id}")).Value);

        // A deal without a value gets its first one: nothing is replaced.
        var empty = await api.CreateDealAsync("Deck", acme.Id);
        await api.SendOkAsync<CaptureSavedDto>(HttpMethod.Post, Confirm, new { contact, deal = new { id = empty.Id, value = 700 } });
        Assert.Equal(700m, (await api.GetAsync<DealDto>($"/api/v1/deals/{empty.Id}")).Value);
    }

    [Fact]
    public async Task An_amount_the_AI_left_out_comes_back_as_a_question()
    {
        var api = await SignUpWithAiAsync(_factory);
        _factory.Ai.Script(Answer(value: ""));
        var reading = (await api.SendOkAsync<CaptureProposalDto>(HttpMethod.Post, Propose, new { text = Text })).Reading!;
        Assert.Equal((null, 4800m), (reading.Deal!.Value, reading.AskValue));
    }

    [Fact]
    public async Task When_the_last_part_fails_nothing_is_saved()
    {
        var api = await CrmApi.SignUpAsync(_factory);
        var acme = await api.CreateCompanyAsync("Acme", new { phone = "704-555-0100" });
        var deal = await api.CreateDealAsync("Roof", acme.Id, extra: new { value = 1000 });
        var before = await CountsAsync(api.AccountId);

        var problem = await ProblemAsync(await api.Http.PostAsJsonAsync(Confirm, new
        {
            contact = new { newPersonName = "Mike", companyId = acme.Id },
            activity = new { type = 1, direction = 1, summary = Text },
            deal = new { id = deal.Id, value = 4800, changeValue = true },
            tasks = new object[] { new { title = "Fine" }, new { title = " " } },
        }), HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("tasks[1].title", out _));

        Assert.Equal(before, await CountsAsync(api.AccountId));
        Assert.Equal(1000m, (await api.GetAsync<DealDto>($"/api/v1/deals/{deal.Id}")).Value);

        // The Do Not Contact rule of the normal command, after a new phone was already written.
        await api.SendAsync(HttpMethod.Put, $"/api/v1/companies/{acme.Id}/do-not-contact", new { doNotContact = true });
        await ProblemAsync(await api.Http.PostAsJsonAsync(Confirm, new { contact = new { companyId = acme.Id }, phone = "704-555-0199", activity = new { type = 1, direction = 1, summary = Text } }),
            HttpStatusCode.Conflict, "do_not_contact");
        Assert.Equal("704-555-0100", (await api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{acme.Id}")).Company.Phone);
    }

    [Fact]
    public async Task Another_accounts_ids_are_404_and_save_nothing()
    {
        var other = await CrmApi.SignUpAsync(_factory);
        var theirCompany = await other.CreateCompanyAsync();
        var theirPerson = await other.CreatePersonAsync("Theirs", theirCompany.Id);
        var theirDeal = await other.CreateDealAsync("Theirs", theirCompany.Id);
        var api = await CrmApi.SignUpAsync(_factory);
        var mine = await api.CreateCompanyAsync();
        var before = await CountsAsync(api.AccountId);
        var tasks = new[] { new { title = "x" } };

        object[] attempts =
        [
            new { contact = new { companyId = theirCompany.Id }, tasks },
            new { contact = new { personId = theirPerson.Id }, tasks },
            new { contact = new { newPersonName = "New", companyId = theirCompany.Id }, tasks },
            new { contact = new { companyId = mine.Id }, tasks, deal = new { id = theirDeal.Id, value = 1 } },
        ];
        foreach (var body in attempts)
        {
            await ProblemAsync(await api.Http.PostAsJsonAsync(Confirm, body), HttpStatusCode.NotFound, "not_found");
        }

        Assert.Equal(before, await CountsAsync(api.AccountId));
        Assert.Empty(await api.GetAsync<List<CaptureOpenDeal>>($"/api/v1/capture/deals?companyId={theirCompany.Id}"));
    }

    [Fact]
    public async Task Asked_not_to_be_contacted_logs_it_stops_contact_and_closes_reminders()
    {
        var api = await CrmApi.SignUpAsync(_factory);
        var acme = await api.CreateCompanyAsync();
        var mike = await api.CreatePersonAsync("Mike", acme.Id);
        await api.Http.PostAsJsonAsync("/api/v1/activities/with-follow-up", new { type = 1, direction = 1, summary = "x", personId = mike.Id });
        var own = await api.CreateTaskAsync("My own task", personId: mike.Id);

        await api.SendOkAsync<CaptureSavedDto>(HttpMethod.Post, Confirm, new
        {
            contact = new { personId = mike.Id }, activity = new { type = 2, direction = 2, summary = "He said stop emailing" }, optOut = new { wholeCompany = false },
        });
        Assert.True((await api.GetAsync<PersonDto>($"/api/v1/people/{mike.Id}")).DoNotContact);
        Assert.False((await api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{acme.Id}")).Company.DoNotContact);
        Assert.Equal(own.Id, Assert.Single((await api.GetAsync<PagedResult<TaskDto>>("/api/v1/tasks?done=false")).Items).Id);
    }

    [Theory]
    [InlineData("""{ "tasks": [{ "title": "x" }] }""", "contact")]
    [InlineData("""{ "contact": {}, "tasks": [{ "title": "x" }] }""", "contact")]
    [InlineData("""{ "contact": { "newCompanyName": "A" }, "activity": { "type": 1, "direction": 1, "summary": "x", "occurredOn": "2026-12-24" } }""", "activity.occurredOn")]
    [InlineData("""{ "contact": { "newCompanyName": " " }, "tasks": [{ "title": "x" }] }""", "contact.newCompanyName")]
    [InlineData("""{ "contact": { "newCompanyName": "A" }, "deal": { "value": 1 } }""", "deal.title")]
    [InlineData("""{ "contact": { "newCompanyName": "A" }, "deal": { "title": "x", "value": 1.555 } }""", "deal.value")]
    [InlineData("""{ "contact": { "newCompanyName": "A" }, "email": "nope" }""", "email")]
    public async Task Wrong_input_names_the_field_and_saves_nothing(string json, string field)
    {
        var api = await CrmApi.SignUpAsync(_factory);
        var response = await api.Http.PostAsync(Confirm, new StringContent(json, System.Text.Encoding.UTF8, "application/json"));
        var problem = await ProblemAsync(response, HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _), problem.GetRawText());
        Assert.All(await CountsAsync(api.AccountId), count => Assert.Equal(0, count));
    }
}

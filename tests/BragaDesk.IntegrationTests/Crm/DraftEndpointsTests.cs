using System.Net;
using System.Text.Json;
using BragaDesk.Application.Features.AccountSettings;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Templates;
using BragaDesk.Domain.Ai;
using BragaDesk.Domain.Enums;
using BragaDesk.IntegrationTests.Import;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Crm;

/// <summary>"Draft with AI": what is sent, what is refused, and the plain template when it doesn't work out.</summary>
public sealed class DraftEndpointsTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    private static string Draft(string body, string subject = "About the roof") => JsonSerializer.Serialize(new { subject, body });

    private static Task<MessageTemplateDto> EmailAsync(CrmApi api, string body = "Hi {FirstName},\n\nHow is it going?\n\n{MyName}") =>
        api.PostAsync<MessageTemplateDto>("/api/v1/templates", new { name = "Hello", channel = 1, subject = "Hello {Company}", body });

    [Fact]
    public async Task A_draft_is_filled_in_and_costs_are_recorded()
    {
        var api = await CaptureEndpointsTests.SignUpWithAiAsync(factory);
        var mike = await api.CreatePersonAsync("Mike Johnson", (await api.CreateCompanyAsync("Acme")).Id);
        var template = await EmailAsync(api);
        factory.Ai.Script(Draft("Hi {FirstName},\n\nThank you for the call.\n\n{MyName}"));

        var drafted = await api.SendOkAsync<DraftedMessageDto>(HttpMethod.Post, $"/api/v1/templates/{template.Id}/draft", new { personId = mike.Id });

        Assert.True(drafted.IsDraft);
        Assert.StartsWith("Hi Mike,\n\nThank you for the call.\n\n", drafted.Message.Body);
        Assert.Equal("claude-sonnet-5-6", Assert.Single(factory.Ai.Calls).Model);
        var usage = await factory.QueryDbAsync(db => db.AiUsages.IgnoreQueryFilters().SingleAsync(u => u.AccountId == api.AccountId));
        Assert.Equal((AiFeature.Draft, 0.004m), (usage.Feature, usage.CostUsd));
    }

    [Fact]
    public async Task Only_the_allowed_data_is_sent_never_import_notes_tags_or_where_they_are()
    {
        var api = await CaptureEndpointsTests.SignUpWithAiAsync(factory, new { aboutMyWork = "I repair roofs.", neverUseWords = new[] { "synergy" } });
        await api.ImportAsync(new TestFile("maple.csv", System.Text.Encoding.UTF8.GetBytes(
            "Company,City,State,Industry,Segment,Phone,Why contact,Approx size,Person 1 Name,Person 1 Title,People confidence\n" +
            "Acme,Mapleton,NC,Plumbing,2-Lantern Row,704-555-0142,GuessedReason,GuessedSize,Mike Johnson,Boss,High\n")), "maple county");
        var acme = (await api.GetAsync<Application.Common.Paging.PagedResult<CompanyDto>>("/api/v1/companies")).Items[0];
        await api.LogAsync(ActivityType.Call, ActivityDirection.Inbound, "Asked about the roof", acme.Id, acme.PrimaryContact!.Id, occurredUtc: new DateTime(2026, 12, 15, 15, 0, 0, DateTimeKind.Utc));
        await api.LogAsync(ActivityType.Call, ActivityDirection.Outbound, "SomebodyElsesCall", (await api.CreateCompanyAsync("Other")).Id);
        var template = await EmailAsync(api);

        foreach (var who in new object[] { new { companyId = acme.Id, instruction = "mention the lunch" }, new { companyId = acme.Id, personId = acme.PrimaryContact.Id, instruction = "mention the lunch" } })
        {
            factory.Ai.Script(Draft("Hi {FirstName}"));
            await api.SendOkAsync<DraftedMessageDto>(HttpMethod.Post, $"/api/v1/templates/{template.Id}/draft", who);
            var request = Assert.Single(factory.Ai.Calls).Request;
            var input = JsonDocument.Parse(request.Input).RootElement;

            Assert.Equal(["template", "firstName", "company", "aboutMyWork", "instruction", "activities", "neverUse"], input.EnumerateObject().Select(p => p.Name));
            Assert.Equal("Acme", input.GetProperty("company").GetString());
            Assert.Equal("Tuesday, December 15, 2026: call, they contacted me. Asked about the roof", Assert.Single(input.GetProperty("activities").EnumerateArray()).GetString());

            var sent = request.Input + request.Instructions + request.Schema;
            foreach (var secret in new[] { "GuessedReason", "GuessedSize", "lantern row", "maple", "Mapleton", "confidence", "Plumbing", "704-555", "Johnson", "Boss", "SomebodyElsesCall" })
            {
                Assert.DoesNotContain(secret, sent, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Theory]
    [InlineData("It costs $4,800.")]
    [InlineData("I can offer synergy.")]
    [InlineData("I work with small businesses.")]
    [InlineData("I can come on Tuesday.")]
    public async Task A_draft_that_fails_our_checks_twice_gives_the_plain_template(string bad)
    {
        var api = await CaptureEndpointsTests.SignUpWithAiAsync(factory, new { neverUseWords = new[] { "Synergy" } });
        var acme = await api.CreateCompanyAsync("Acme");
        var template = await EmailAsync(api);

        factory.Ai.Script(Draft(bad), Draft("Hi {FirstName}, thank you."));
        Assert.True((await api.SendOkAsync<DraftedMessageDto>(HttpMethod.Post, $"/api/v1/templates/{template.Id}/draft", new { companyId = acme.Id })).IsDraft);

        factory.Ai.Script(Draft(bad), Draft(bad));
        var plain = await api.SendOkAsync<DraftedMessageDto>(HttpMethod.Post, $"/api/v1/templates/{template.Id}/draft", new { companyId = acme.Id });
        Assert.False(plain.IsDraft);
        Assert.StartsWith("Hello,\n\nHow is it going?", plain.Message.Body);
        Assert.Equal(2, factory.Ai.Calls.Count);
    }

    [Fact]
    public async Task The_observation_stays_for_the_user_and_a_filled_template_says_so()
    {
        var api = await CaptureEndpointsTests.SignUpWithAiAsync(factory);
        var acme = await api.CreateCompanyAsync("Acme");
        var template = await EmailAsync(api, "Hi {FirstName},\n\n{Observation}\n\n{MyName}");

        Assert.True((await api.GetAsync<FilledMessageDto>($"/api/v1/templates/{template.Id}/message?companyId={acme.Id}")).NeedsObservation);
        factory.Ai.Script(Draft("Hi {FirstName}, your new trucks look good."), Draft("Hi {FirstName},\n\n{Observation}"));
        var drafted = await api.SendOkAsync<DraftedMessageDto>(HttpMethod.Post, $"/api/v1/templates/{template.Id}/draft", new { companyId = acme.Id });
        Assert.True(drafted is { IsDraft: true, Message.NeedsObservation: true });
        Assert.Contains("{Observation}", drafted.Message.Body);
    }

    [Fact]
    public async Task Refusals_are_the_same_as_for_a_template_and_no_call_is_made()
    {
        var api = await CaptureEndpointsTests.SignUpWithAiAsync(factory);
        var other = await CrmApi.SignUpAsync(factory);
        var theirs = await other.CreateCompanyAsync();
        var stop = await api.CreateCompanyAsync("Stop", new { doNotContact = true });
        var template = await EmailAsync(api);
        factory.Ai.Script();
        Task<HttpResponseMessage> Ask(Guid id, object body) => api.Http.PostAsJsonAsync($"/api/v1/templates/{id}/draft", body);

        await ProblemAsync(await Ask(template.Id, new { companyId = stop.Id }), HttpStatusCode.Conflict, "do_not_contact");
        await ProblemAsync(await Ask(template.Id, new { companyId = theirs.Id }), HttpStatusCode.NotFound, "not_found");
        await ProblemAsync(await Ask((await EmailAsync(other)).Id, new { companyId = stop.Id }), HttpStatusCode.NotFound, "not_found");
        await ProblemAsync(await Ask(template.Id, new { companyId = stop.Id, instruction = new string('x', 501) }), HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.Empty(factory.Ai.Calls);

        factory.Ai.Fail(AiOutcome.ProviderError);
        await ProblemAsync(await Ask(template.Id, new { companyId = (await api.CreateCompanyAsync()).Id }), HttpStatusCode.ServiceUnavailable, "ai_failed");
    }

    [Fact]
    public async Task Settings_keep_what_is_absent_and_refuse_wrong_caps()
    {
        var api = await CaptureEndpointsTests.SignUpWithAiAsync(factory, new { aboutMyWork = " I repair roofs. ", neverUseWords = new[] { "Synergy", "synergy" }, aiDailyCapUsd = 2.5 });
        await CaptureEndpointsTests.SettingsAsync(api, new { });
        var settings = await api.GetAsync<AccountSettingsDto>("/api/v1/account/settings");
        Assert.Equal((true, 2.5m, 10m, "I repair roofs."), (settings.AiEnabled, settings.AiDailyCapUsd, settings.AiMonthlyCapUsd, settings.AboutMyWork));
        Assert.Equal(["Synergy"], settings.NeverUseWords);

        foreach (var wrong in new object[] { -1, 50.01, 1.234 })
        {
            var response = await api.SendAsync(HttpMethod.Put, "/api/v1/account/settings",
                new { timeZoneId = "America/New_York", followUpCadenceDays = 7, followUpMaxAttempts = 3, staleDealDays = 14, aiDailyCapUsd = wrong });
            await ProblemAsync(response, HttpStatusCode.UnprocessableEntity, "validation_failed");
        }

        await CaptureEndpointsTests.SettingsAsync(api, new { aboutMyWork = "", neverUseWords = Array.Empty<string>() });
        settings = await api.GetAsync<AccountSettingsDto>("/api/v1/account/settings");
        Assert.Null(settings.AboutMyWork);
        Assert.Empty(settings.NeverUseWords);
    }

    [Fact]
    public async Task Starters_fit_any_trade()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var starters = await api.PostAsync<List<MessageTemplateDto>>("/api/v1/templates/starters", new { });
        Assert.Equal(4, starters.Count);
        Assert.Contains("{Observation}", starters.Single(s => s.Name == "First email").Body);
        Assert.All(starters, s => Assert.DoesNotMatch(@"(?i)\b(small|local|area|website|software|roof)\b", (s.Subject + s.Body).Replace("{Website}", string.Empty)));
    }
}

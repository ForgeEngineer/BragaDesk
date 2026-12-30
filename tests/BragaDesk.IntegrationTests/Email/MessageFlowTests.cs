using System.Net;
using System.Text;
using System.Text.Json;
using BragaDesk.Application.Features.AccountSettings;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Email;
using BragaDesk.Application.Features.Messages;
using BragaDesk.Application.Features.People;
using BragaDesk.Application.Features.Templates;
using BragaDesk.Domain.Enums;
using BragaDesk.IntegrationTests.Crm;
using MimeKit;
using Xunit.Abstractions;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Email;

/// <summary>
/// From template to mailbox, through a real SMTP server on this computer: the footer, the observation, what is missing, and
/// who may not be written to. The API is called directly, so no screen helps.
/// </summary>
public sealed class MessageFlowTests : IClassFixture<EmailTests.Setup>
{
    private const string Address = "1 Main St\nMapleton, NC 28000";
    private const string OptOut = "Not interested? Reply \"no thanks\" and I won't write again.";
    private const string Noticed = "Your new sign is easy to read from the road.";
    private readonly BragaDeskApiFactory _factory;
    private readonly MailLab _lab;
    private readonly ITestOutputHelper _output;

    public MessageFlowTests(EmailTests.Setup setup, ITestOutputHelper output)
    {
        (_factory, _lab, _output) = (setup.Factory, setup.Lab, output);
        _lab.HasSentFolder = true;
        _factory.Clock.Reset();
    }

    [Fact]
    public async Task The_first_email_arrives_character_for_character_as_the_preview_showed_it()
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api, "Odette Núñez", "Acme & Sons");
        await ObserveAsync(api, to.CompanyId!.Value, Noticed);
        var first = await StarterAsync(api, "First email");

        var filled = await api.GetAsync<FilledMessageDto>($"/api/v1/templates/{first.Id}/message?personId={to.Id}");
        var context = await ContextAsync(api, to);
        Assert.Equal("A question about Acme & Sons", filled.Subject);
        Assert.Equal((Noticed, $"{Address}\n\n{OptOut}", true), (context.Observation.Text, context.Footer, context.FooterRequired));
        Assert.Empty(context.Empty);
        var body = filled.Body.Replace("{Observation}", context.Observation.Text);
        var preview = $"{body}\n\n{context.Footer}";
        Assert.Equal(
            "Hi Odette,\n\n" + Noticed + "\n\nI'm Pat Owner, from Rivera Co. We build tools for busy shops — “no fuss”.\n\n" +
            "Is there something at Acme & Sons we could help with? If so, I'd be glad to talk. If we're not the right fit, I'll tell you.\n\n" +
            "Thanks,\nPat Owner\nRivera Co · rivera.example\n\n" + Address + "\n\n" + OptOut,
            preview.Replace((await MeAsync(api)), "Pat Owner"));

        var sent = await SendAsync(api, to, filled.Subject!, body, new { seenFooter = context.Footer });

        var arrived = Parse(Assert.Single(_lab.To(to.Email!)).Raw);
        Assert.Equal(preview, TextOf(arrived));
        Assert.Equal(filled.Subject, arrived.Subject);
        Assert.Equal(preview, (await api.GetAsync<EmailTextDto>($"/api/v1/emails/{sent.Id}")).Text);
        _output.WriteLine($"From: {arrived.From}\nTo: {arrived.To}\nSubject: {arrived.Subject}\n\n{TextOf(arrived)}");

        // The other ways out give the very same text.
        var copied = await api.SendOkAsync<CheckedMessageDto>(HttpMethod.Post, "/api/v1/messages/check",
            Check(to, filled.Subject, body, new { observationAgain = true, seenFooter = context.Footer }));
        Assert.Equal((filled.Subject, preview), (copied.Subject, copied.Text));
    }

    [Fact]
    public async Task A_ZIP_code_a_distance_and_the_starting_place_never_go_into_an_email()
    {
        var api = await ReadyAsync(new { startingPlace = "Spokane, WA" });
        var company = await api.CreateCompanyAsync("Acme", new { city = "Raleigh", state = "NC", zipCode = "27601-1459" });
        Assert.NotNull(company.DistanceMiles);
        var to = await api.CreatePersonAsync("Odette Marsh", company.Id, new { email = $"to-{Guid.NewGuid():N}@x.example" });
        await ObserveAsync(api, company.Id, Noticed);
        var first = await StarterAsync(api, "First email");
        var filled = await api.GetAsync<FilledMessageDto>($"/api/v1/templates/{first.Id}/message?personId={to.Id}");

        await SendAsync(api, to, filled.Subject!, filled.Body.Replace("{Observation}", Noticed), new { seenFooter = (await ContextAsync(api, to)).Footer });

        var arrived = Parse(Assert.Single(_lab.To(to.Email!)).Raw);
        foreach (var secret in new[] { "27601", "1459", "Spokane", "Raleigh", "miles", company.DistanceMiles.ToString()! })
        {
            Assert.DoesNotContain(secret, arrived.Subject + TextOf(arrived), StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task The_footer_is_added_once_whatever_the_message_says_even_the_same_address()
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api);
        var body = $"Hello, our office is at:\n{Address}\nCome by.";

        await SendAsync(api, to, "Hello", body);

        // The user's own words are theirs; under them the app's footer, exactly one.
        var text = TextOf(Parse(Assert.Single(_lab.To(to.Email!)).Raw));
        Assert.Equal($"{body}\n\n{Address}\n\n{OptOut}", text);
        Assert.Equal(2, text.Split(OptOut).Length);

        // Not even the whole footer in the message changes what the app does.
        var other = await PersonAsync(api);
        var pasted = $"Hello.\n\n{Address}\n\n{OptOut}";
        await SendAsync(api, other, "Hello", pasted);
        Assert.Equal($"{pasted}\n\n{Address}\n\n{OptOut}", TextOf(Parse(Assert.Single(_lab.To(other.Email!)).Raw)));
    }

    [Fact]
    public async Task What_is_missing_is_refused_by_the_server_all_of_it_at_once_for_every_way_out()
    {
        var api = await ReadyAsync(new { postalAddress = "", whatWeDo = "" });
        var to = await PersonAsync(api);
        var filled = await api.GetAsync<FilledMessageDto>($"/api/v1/templates/{(await StarterAsync(api, "First email")).Id}/message?personId={to.Id}");

        var sending = await ProblemAsync(await PostAsync(api, to, filled.Subject!, filled.Body), HttpStatusCode.Conflict, "message_incomplete");
        var copying = await ProblemAsync(await CheckAsync(api, to, filled.Subject, filled.Body), HttpStatusCode.Conflict, "message_incomplete");

        foreach (var problem in new[] { sending, copying })
        {
            Assert.Equal([1, 2, 7], problem.GetProperty("missing").EnumerateArray().Select(m => m.GetInt32()));
            Assert.Equal("This message still needs what you noticed about them, what you do and your postal address.", problem.GetProperty("detail").GetString());
        }

        Assert.Empty(_lab.To(to.Email!));
        Assert.Equal(0, await _factory.QueryDbAsync(db => db.SentEmails.IgnoreQueryFilters().CountAsync(e => e.AccountId == api.AccountId)));
    }

    [Fact]
    public async Task A_follow_up_without_the_placeholder_is_not_blocked_by_an_empty_or_an_old_observation()
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api);
        var followUp = await StarterAsync(api, "7-day follow-up");
        var filled = await api.GetAsync<FilledMessageDto>($"/api/v1/templates/{followUp.Id}/message?personId={to.Id}");
        Assert.False(filled.NeedsObservation);
        await SendAsync(api, to, filled.Subject!, filled.Body);

        await ObserveAsync(api, to.CompanyId!.Value, Noticed);
        _factory.Clock.Set(DateTime.UtcNow.AddDays(90));
        await SendAsync(api, to, filled.Subject!, filled.Body);
        Assert.Null((await ContextAsync(api, to)).Observation.UsedUtc);
        Assert.Equal(2, _lab.To(to.Email!).Count());
    }

    [Fact]
    public async Task Do_not_contact_on_the_company_blocks_someone_added_afterwards_in_every_way()
    {
        var api = await ReadyAsync(new { aiEnabled = true });
        var company = await api.CreateCompanyAsync("Stop Inc");
        await api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{company.Id}/do-not-contact", new { doNotContact = true });
        var added = await api.CreatePersonAsync("New Person", company.Id, new { email = $"new-{Guid.NewGuid():N}@x.example" });
        var template = await StarterAsync(api, "7-day follow-up");
        _factory.Ai.Script();

        foreach (var response in new[]
        {
            await PostAsync(api, added, "Hello", "Hi"),
            await CheckAsync(api, added, "Hello", "Hi"),
            await CheckAsync(api, added, null, "Hi", new { channel = 2 }),
            await api.Http.GetAsync($"/api/v1/messages/context?personId={added.Id}"),
            await api.Http.PostAsJsonAsync($"/api/v1/templates/{template.Id}/draft", new { personId = added.Id }),
        })
        {
            await ProblemAsync(response, HttpStatusCode.Conflict, "do_not_contact");
        }

        Assert.Empty(_factory.Ai.Calls);
        Assert.Empty(_lab.To(added.Email!));

        // The same address under another name, somewhere else in the account.
        var elsewhere = await PersonAsync(api, address: added.Email);
        await ProblemAsync(await PostAsync(api, elsewhere, "Hello", "Hi"), HttpStatusCode.Conflict, "do_not_contact");
        await ProblemAsync(await CheckAsync(api, elsewhere, "Hello", "Hi"), HttpStatusCode.Conflict, "do_not_contact");
        Assert.Empty(_lab.To(added.Email!));
    }

    // ---- The observation ---------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_sent_email_uses_the_observation_up_and_a_new_text_is_unused_again()
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api, "Odette Smith");
        var company = to.CompanyId!.Value;
        _factory.Clock.Set(new DateTime(2026, 12, 28, 17, 0, 0, DateTimeKind.Utc));
        Assert.Equal((false, null), Used(await ObserveAsync(api, company, Noticed)));

        // Refused by their server: nothing went out, so it is still unused.
        var refused = await api.CreatePersonAsync("Ref Used", company, new { email = $"refused-{Guid.NewGuid():N}@x.example" });
        Assert.Equal(EmailStatus.Failed, (await SendAsync(api, refused, "Hi", $"Hi! {Noticed}")).Status);
        Assert.Null((await ContextAsync(api, to)).Observation.UsedNote);

        await SendAsync(api, to, "Hi", $"Hi! {Noticed}");
        Assert.Equal("You used this on Dec 28 with Odette.", (await ContextAsync(api, to)).Observation.UsedNote);

        var asked = await ProblemAsync(await PostAsync(api, to, "Hi", Noticed, new { evenIfRecent = true }), HttpStatusCode.Conflict, "observation_used");
        Assert.Equal("You used this on Dec 28 with Odette.", asked.GetProperty("detail").GetString());
        await ProblemAsync(await CheckAsync(api, to, "Hi", Noticed), HttpStatusCode.Conflict, "observation_used");
        await SendAsync(api, to, "Hi", Noticed, new { evenIfRecent = true, observationAgain = true });

        Assert.Equal((false, null), Used(await ObserveAsync(api, company, "They hired two people.")));
        await SendAsync(api, to, "Hi", "They hired two people.", new { evenIfRecent = true });

        static (bool, string?) Used(ObservationDto o) => (o.UsedUtc is not null, o.UsedNote);
    }

    [Fact]
    public async Task After_60_days_it_has_to_be_confirmed_and_that_renews_the_date()
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api);
        _factory.Clock.Set(new DateTime(2026, 10, 1, 15, 0, 0, DateTimeKind.Utc));
        await ObserveAsync(api, to.CompanyId!.Value, Noticed);
        _factory.Clock.Set(new DateTime(2026, 11, 30, 15, 0, 0, DateTimeKind.Utc)); // day 60
        Assert.False((await ContextAsync(api, to)).Observation.IsOld);
        _factory.Clock.Set(new DateTime(2026, 12, 1, 15, 0, 0, DateTimeKind.Utc));

        var old = (await ContextAsync(api, to)).Observation;
        Assert.Equal((true, "You wrote this on Oct 1."), (old.IsOld, old.OldNote));
        await ProblemAsync(await PostAsync(api, to, "Hi", Noticed), HttpStatusCode.Conflict, "observation_old");
        await ProblemAsync(await CheckAsync(api, to, "Hi", Noticed), HttpStatusCode.Conflict, "observation_old");

        var renewed = await api.SendOkAsync<ObservationDto>(HttpMethod.Post, $"/api/v1/companies/{to.CompanyId}/observation/still-true");
        Assert.Equal((Noticed, false, _factory.Clock.UtcNow), (renewed.Text, renewed.IsOld, renewed.WrittenUtc!.Value));
        await SendAsync(api, to, "Hi", Noticed);
    }

    [Fact]
    public async Task Someone_without_a_company_has_their_own_and_a_logged_message_marks_it()
    {
        var api = await ReadyAsync();
        var alone = await api.CreatePersonAsync("Sam Stone", extra: new { email = $"sam-{Guid.NewGuid():N}@x.example" });
        var url = $"/api/v1/people/{alone.Id}/observation";
        await api.SendOkAsync<ObservationDto>(HttpMethod.Put, url, new { text = Noticed });
        Assert.Equal(alone.Id, (await ContextAsync(api, alone)).PersonId);

        Task<ActivityDto> LogAsync(ActivityDirection direction, string used) => api.PostAsync<ActivityDto>(
            "/api/v1/activities", new { type = 2, direction, summary = "Sent an email", personId = alone.Id, occurredUtc = "2026-12-20T17:00:00Z", usedObservation = used });
        await LogAsync(ActivityDirection.Outbound, "Another text"); // it was changed in the meantime
        await LogAsync(ActivityDirection.Inbound, Noticed);
        Assert.Null((await api.GetAsync<ObservationDto>(url)).UsedUtc);
        await LogAsync(ActivityDirection.Outbound, Noticed);
        var used = await api.GetAsync<ObservationDto>(url);
        Assert.Equal((new DateTime(2026, 12, 20, 17, 0, 0, DateTimeKind.Utc), "Sam"), (used.UsedUtc!.Value, used.UsedWith));

        // The same with a reminder, for a person at a company: the company's observation.
        var to = await PersonAsync(api, "Odette Smith");
        await ObserveAsync(api, to.CompanyId!.Value, Noticed);
        await api.PostAsync<JsonElement>("/api/v1/activities/with-follow-up", new { type = 5, direction = 1, summary = "Sent a LinkedIn message", personId = to.Id, usedObservation = Noticed });
        Assert.Equal("Odette", (await ContextAsync(api, to)).Observation.UsedWith);
        await ProblemAsync(
            await api.SendAsync(HttpMethod.Put, $"/api/v1/people/{to.Id}/observation", new { text = "x" }), HttpStatusCode.UnprocessableEntity, "observation_from_company");
        await ProblemAsync(
            await api.SendAsync(HttpMethod.Put, url, new { text = "Hi {Company}" }), HttpStatusCode.UnprocessableEntity, "validation_failed");
    }

    [Fact]
    public async Task The_AI_never_gets_the_observation_and_a_template_as_written_gets_no_draft()
    {
        var api = await ReadyAsync(new { aiEnabled = true });
        var to = await PersonAsync(api);
        await ObserveAsync(api, to.CompanyId!.Value, Noticed);
        await SendAsync(api, to, Noticed, $"Hi! {Noticed}"); // in the subject too, which the timeline repeats
        await api.LogAsync(ActivityType.Call, ActivityDirection.Outbound, "Called", to.CompanyId, to.Id);
        var first = await StarterAsync(api, "First email");
        _factory.Ai.Script("nonsense", "nonsense");

        await api.SendOkAsync<DraftedMessageDto>(HttpMethod.Post, $"/api/v1/templates/{first.Id}/draft", new { personId = to.Id });

        Assert.NotEmpty(_factory.Ai.Calls);
        Assert.All(_factory.Ai.Calls, c => Assert.DoesNotContain("easy to read", c.Request.Input + c.Request.Instructions));
        Assert.Contains("{Observation}", _factory.Ai.Calls.First().Request.Input);

        var fields = new { name = first.Name, channel = 1, subject = first.Subject, body = first.Body, useAsWritten = true };
        Assert.True((await api.SendOkAsync<MessageTemplateDto>(HttpMethod.Put, $"/api/v1/templates/{first.Id}", fields)).UseAsWritten);
        _factory.Ai.Script();
        await ProblemAsync(
            await api.Http.PostAsJsonAsync($"/api/v1/templates/{first.Id}/draft", new { personId = to.Id }), HttpStatusCode.Conflict, "template_as_written");
        Assert.Empty(_factory.Ai.Calls);

        // Absent in a later change: it stays on.
        var kept = await api.SendOkAsync<MessageTemplateDto>(HttpMethod.Put, $"/api/v1/templates/{first.Id}", new { name = "Mine", channel = 1, subject = "Hi", body = "Hi" });
        Assert.True(kept.UseAsWritten);
    }

    // ---- Questions and settings --------------------------------------------------------------------------------------

    [Fact]
    public async Task A_word_to_avoid_is_asked_about_and_then_sent()
    {
        var api = await ReadyAsync(new { neverUseWords = new[] { "developer" } });
        var to = await PersonAsync(api);

        var asked = await ProblemAsync(await PostAsync(api, to, "Hello", "Are you the Developer?"), HttpStatusCode.Conflict, "words_to_avoid");
        Assert.Equal(("This message says \"developer\".", "developer"), (asked.GetProperty("detail").GetString(), asked.GetProperty("words")[0].GetString()));
        await ProblemAsync(await CheckAsync(api, to, null, "Hi developer", new { channel = 2 }), HttpStatusCode.Conflict, "words_to_avoid");
        Assert.Empty(_lab.To(to.Email!));

        await SendAsync(api, to, "Hello", "Are you the Developer?", new { wordsAnyway = true });
        Assert.Single(_lab.To(to.Email!));
    }

    [Fact]
    public async Task A_footer_that_changed_since_it_was_shown_sends_nothing()
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api);
        var shown = (await ContextAsync(api, to)).Footer;
        await CaptureEndpointsTests.SettingsAsync(api, new { optOutSentence = "Tell me to stop." });

        await ProblemAsync(await PostAsync(api, to, "Hello", "Hi", new { seenFooter = shown }), HttpStatusCode.Conflict, "footer_changed");
        await ProblemAsync(await CheckAsync(api, to, "Hello", "Hi", new { seenFooter = shown }), HttpStatusCode.Conflict, "footer_changed");
        await ProblemAsync(await PostAsync(api, to, "Hello", "Hi", new { seenFooter = "" }), HttpStatusCode.Conflict, "footer_changed");
        Assert.Empty(_lab.To(to.Email!));
        await SendAsync(api, to, "Hello", "Hi", new { seenFooter = $"{Address}\n\nTell me to stop." });
    }

    [Fact]
    public async Task After_a_reply_the_footer_is_a_choice_for_a_copied_message_too()
    {
        var api = await ReadyAsync();
        var to = await PersonAsync(api);
        async Task<string> TextAsync(bool includeFooter) =>
            (await api.SendOkAsync<CheckedMessageDto>(HttpMethod.Post, "/api/v1/messages/check", Check(to, "Hello", "Hi", new { includeFooter }))).Text;

        Assert.Equal($"Hi\n\n{Address}\n\n{OptOut}", await TextAsync(false));
        await api.LogAsync(ActivityType.Email, ActivityDirection.Inbound, "Yes", to.CompanyId, to.Id);
        Assert.Equal("Hi", await TextAsync(false));
        Assert.Equal($"Hi\n\n{Address}\n\n{OptOut}", await TextAsync(true));
    }

    [Fact]
    public async Task The_new_settings_are_kept_when_absent_cleared_when_empty_and_checked()
    {
        var api = await CrmApi.SignUpAsync(_factory);
        var fresh = await api.GetAsync<AccountSettingsDto>("/api/v1/account/settings");
        Assert.Equal((null, null, OptOut), (fresh.WhatWeDo, fresh.Website, fresh.OptOutSentence));

        await CaptureEndpointsTests.SettingsAsync(api, new { whatWeDo = " We fix\nroofs. ", website = "https://rivera.example/a", optOutSentence = "Say stop." });
        await CaptureEndpointsTests.SettingsAsync(api, new { });
        var kept = await api.GetAsync<AccountSettingsDto>("/api/v1/account/settings");
        Assert.Equal(("We fix roofs.", "https://rivera.example/a", "Say stop."), (kept.WhatWeDo, kept.Website, kept.OptOutSentence));

        foreach (var wrong in new Dictionary<string, object?>[]
        {
            new() { ["website"] = "not a site" }, new() { ["website"] = "javascript:alert(1)" }, new() { ["whatWeDo"] = "We {do}" },
            new() { ["whatWeDo"] = new string('x', 1001) }, new() { ["optOutSentence"] = new string('x', 301) },
        })
        {
            var body = new Dictionary<string, object?>(wrong) { ["timeZoneId"] = "America/New_York", ["followUpCadenceDays"] = 7, ["followUpMaxAttempts"] = 3, ["staleDealDays"] = 14 };
            var problem = await ProblemAsync(await api.SendAsync(HttpMethod.Put, "/api/v1/account/settings", body), HttpStatusCode.UnprocessableEntity, "validation_failed");
            Assert.True(problem.GetProperty("errors").TryGetProperty(wrong.Keys.Single(), out _), problem.ToString());
        }

        await CaptureEndpointsTests.SettingsAsync(api, new { whatWeDo = "", website = "", optOutSentence = "" });
        var cleared = await api.GetAsync<AccountSettingsDto>("/api/v1/account/settings");
        Assert.Equal((null, null, OptOut), (cleared.WhatWeDo, cleared.Website, cleared.OptOutSentence));
    }

    [Fact]
    public async Task An_older_template_with_its_own_address_is_marked_and_left_alone()
    {
        var api = await ReadyAsync();
        var body = $"Hi {{FirstName}},\n\nHow are you?\n\n{Address}";
        var mine = await api.PostAsync<MessageTemplateDto>("/api/v1/templates", new { name = "Old", channel = 1, subject = "Hi", body });
        Assert.Equal((body, true), (mine.Body, mine.HasOwnFooter));
        var starters = await api.GetAsync<Application.Common.Paging.PagedResult<MessageTemplateDto>>("/api/v1/templates");
        Assert.True(Assert.Single(starters.Items).HasOwnFooter);
    }

    // ---- Helpers -----------------------------------------------------------------------------------------------------

    private async Task<CrmApi> ReadyAsync(object? settings = null)
    {
        var api = await CrmApi.SignUpAsync(_factory, "Rivera Co");
        await CaptureEndpointsTests.SettingsAsync(api, new { postalAddress = Address, whatWeDo = "We build tools for busy shops — “no fuss”.", website = "rivera.example" });
        if (settings is not null)
        {
            await CaptureEndpointsTests.SettingsAsync(api, settings);
        }

        var mailbox = new
        {
            fromName = "Pat Owner", emailAddress = "me@rivera.example", username = "me@rivera.example", password = MailLab.Password,
            smtpHost = "localhost", smtpPort = _lab.SmtpPort, imapHost = "localhost", imapPort = _lab.ImapPort, saveCopy = true, dailyLimit = 20,
        };
        Assert.Equal(MailboxState.Connected, (await api.SendOkAsync<MailboxDto>(HttpMethod.Put, "/api/v1/mailbox", mailbox)).State);
        return api;
    }

    private static async Task<string> MeAsync(CrmApi api) => (await api.GetAsync<JsonElement>("/api/v1/auth/me")).GetProperty("name").GetString()!;

    private static async Task<PersonDto> PersonAsync(CrmApi api, string name = "Pat Lee", string? company = null, string? address = null) =>
        await api.CreatePersonAsync(
            name, (await api.CreateCompanyAsync(company ?? $"Co {Guid.NewGuid():N}")).Id, new { email = address ?? $"to-{Guid.NewGuid():N}@x.example" });

    private static async Task<MessageTemplateDto> StarterAsync(CrmApi api, string name) =>
        (await api.PostAsync<List<MessageTemplateDto>>("/api/v1/templates/starters", new { })).Single(t => t.Name == name);

    private static Task<ObservationDto> ObserveAsync(CrmApi api, Guid companyId, string text) =>
        api.SendOkAsync<ObservationDto>(HttpMethod.Put, $"/api/v1/companies/{companyId}/observation", new { text });

    private static Task<MessageContextDto> ContextAsync(CrmApi api, PersonDto to) => api.GetAsync<MessageContextDto>($"/api/v1/messages/context?personId={to.Id}");

    private static Dictionary<string, object?> With(Dictionary<string, object?> body, object? extra)
    {
        foreach (var property in extra?.GetType().GetProperties() ?? [])
        {
            body[property.Name] = property.GetValue(extra);
        }

        return body;
    }

    private static Task<HttpResponseMessage> PostAsync(CrmApi api, PersonDto to, string subject, string body, object? extra = null) =>
        api.Http.PostAsJsonAsync("/api/v1/emails", With(
            new() { ["key"] = Guid.NewGuid(), ["companyId"] = to.CompanyId, ["personId"] = to.Id, ["to"] = to.Email, ["subject"] = subject, ["body"] = body }, extra));

    private static async Task<EmailDto> SendAsync(CrmApi api, PersonDto to, string subject, string body, object? extra = null)
    {
        var response = await PostAsync(api, to, subject, body, extra);
        await api.Http.ExpectAsync(response, HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<EmailDto>())!;
    }

    private static Dictionary<string, object?> Check(PersonDto to, string? subject, string body, object? extra = null) =>
        With(new() { ["companyId"] = to.CompanyId, ["personId"] = to.Id, ["channel"] = 1, ["subject"] = subject, ["body"] = body }, extra);

    private static Task<HttpResponseMessage> CheckAsync(CrmApi api, PersonDto to, string? subject, string body, object? extra = null) =>
        api.Http.PostAsJsonAsync("/api/v1/messages/check", Check(to, subject, body, extra));

    private static MimeMessage Parse(string raw) => MimeMessage.Load(new MemoryStream(Encoding.Latin1.GetBytes(raw)));

    // The end of the transmission adds one line end; nothing else may differ.
    private static string TextOf(MimeMessage message)
    {
        var text = Assert.IsType<TextPart>(message.Body).Text.ReplaceLineEndings("\n");
        return text.EndsWith('\n') ? text[..^1] : text;
    }
}

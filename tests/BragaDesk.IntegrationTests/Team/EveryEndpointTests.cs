using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Deals;
using BragaDesk.Application.Features.People;
using BragaDesk.Application.Features.Team;
using BragaDesk.Domain.Enums;
using BragaDesk.IntegrationTests.Crm;
using BragaDesk.IntegrationTests.Import;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace BragaDesk.IntegrationTests.Team;

/// <summary>
/// The rule of every endpoint, in one table. An endpoint that is not in it fails <see cref="Every_endpoint_has_a_rule"/>, so
/// nobody can add one without deciding who may use it. Each is then really called by a member, by somebody who was removed, and
/// by nobody at all.
/// </summary>
public sealed class EveryEndpointTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    internal enum For
    {
        /// <summary>Works without signing in.</summary>
        Anybody,

        /// <summary>Everybody on the team.</summary>
        Team,

        /// <summary>A member gets 403 owner_only.</summary>
        Managers,

        /// <summary>A member may for what they wrote themselves, else 403 not_yours.</summary>
        OwnOnly,
    }

    /// <param name="Member">What a member gets (with <see cref="For.Anybody"/>: what anybody gets) for this body, which is a valid one.</param>
    internal sealed record Rule(For Who, HttpStatusCode Member, Func<World, object?>? Body = null, string Query = "", string? Code = null);

    private static Rule Team(HttpStatusCode member = HttpStatusCode.OK, Func<World, object?>? body = null, string query = "", string? code = null) =>
        new(For.Team, member, body, query, code);

    private static Rule Managers(Func<World, object?>? body = null) => new(For.Managers, HttpStatusCode.Forbidden, body, Code: "owner_only");

    private static Rule OwnOnly() => new(For.OwnOnly, HttpStatusCode.Forbidden, Code: "not_yours");

    private static Rule Anybody(HttpStatusCode status, object? body = null, string? code = null) => new(For.Anybody, status, _ => body, Code: code);

    private const HttpStatusCode Ok = HttpStatusCode.OK, Created = HttpStatusCode.Created, NoContent = HttpStatusCode.NoContent,
        NotFound = HttpStatusCode.NotFound, Conflict = HttpStatusCode.Conflict;

    private static readonly object NoLink = new { token = "invented", name = "X", password = Auth.AuthHttp.StrongPassword };

    internal static readonly Dictionary<string, Rule> Rules = new()
    {
        ["GET health"] = Anybody(Ok),
        ["POST api/v1/auth/register"] = Anybody(HttpStatusCode.UnprocessableEntity, new { email = "x@example.test", password = "weak", name = "X", accountName = "X" }, "validation_failed"),
        ["GET api/v1/auth/registration"] = Anybody(Ok),
        ["POST api/v1/auth/login"] = Anybody(HttpStatusCode.Unauthorized, new { email = "nobody@example.test", password = "x" }, "auth.invalid_credentials"),
        ["POST api/v1/auth/refresh"] = Anybody(HttpStatusCode.Forbidden, code: "auth.csrf_failed"),
        ["POST api/v1/auth/logout"] = Anybody(HttpStatusCode.Forbidden, code: "auth.csrf_failed"),
        ["POST api/v1/auth/invite/open"] = Anybody(NotFound, NoLink, "auth.link_not_valid"),
        ["POST api/v1/auth/invite/accept"] = Anybody(NotFound, NoLink, "auth.link_not_valid"),
        ["POST api/v1/auth/reset/open"] = Anybody(NotFound, NoLink, "auth.link_not_valid"),
        ["POST api/v1/demo/look-around"] = Anybody(HttpStatusCode.Forbidden, new { }, "auth.csrf_failed"),
        ["POST api/v1/demo/register"] = Anybody(
            HttpStatusCode.Forbidden, new { email = "x@example.test", password = "weak", name = "X", accountName = "X", withSampleData = false }, "auth.csrf_failed"),
        ["POST api/v1/auth/reset"] = Anybody(NotFound, NoLink, "auth.link_not_valid"),

        ["POST api/v1/auth/change-password"] = Team(HttpStatusCode.UnprocessableEntity, _ => new { currentPassword = "wrong", newPassword = Auth.AuthHttp.StrongPassword }, code: "validation_failed"),
        ["PUT api/v1/auth/me"] = Team(body: _ => new { name = "Ana" }),
        ["POST api/v1/auth/me/welcome"] = Team(body: _ => new { part = 1 }),
        ["GET api/v1/auth/me"] = Team(),

        ["GET api/v1/account/settings"] = Team(),
        ["GET api/v1/account/settings/help-numbers"] = Team(),
        ["PUT api/v1/account/settings"] = Managers(_ => new { timeZoneId = "America/New_York", followUpCadenceDays = 7, followUpMaxAttempts = 3, staleDealDays = 14 }),

        ["GET api/v1/team"] = Team(),
        ["GET api/v1/team/work"] = Team(),
        ["POST api/v1/team/invites"] = Managers(_ => new { email = Auth.AuthHttp.NewEmail(), role = "Member" }),
        ["POST api/v1/team/invites/{id:guid}/new-link"] = Managers(),
        ["DELETE api/v1/team/invites/{id:guid}"] = Managers(),
        ["PUT api/v1/team/members/{id:guid}/role"] = Managers(_ => new { role = "Owner" }),
        ["POST api/v1/team/members/{id:guid}/remove"] = Managers(_ => new { giveToUserId = (Guid?)null }),
        ["POST api/v1/team/members/{id:guid}/bring-back"] = Managers(),
        ["POST api/v1/team/members/{id:guid}/reset-link"] = Managers(),
        ["DELETE api/v1/team/members/{id:guid}/reset-link"] = Managers(),

        ["GET api/v1/activities"] = Team(),
        ["POST api/v1/activities"] = Team(Created, w => new { type = 1, direction = 1, summary = "x", companyId = w.Company }),
        ["POST api/v1/activities/with-follow-up"] = Team(Created, w => new { type = 1, direction = 1, summary = "x", companyId = w.Company }),
        ["POST api/v1/activities/opt-out"] = Team(Created, w => new { type = 1, direction = 2, summary = "x", companyId = w.Company }),
        ["DELETE api/v1/activities/{id:guid}"] = OwnOnly(),

        ["POST api/v1/capture/propose"] = Team(Conflict, _ => new { text = "Talked to Mike" }, code: "ai_off"),
        ["POST api/v1/capture/confirm"] = Team(body: w => new { contact = new { companyId = w.Company }, tasks = new[] { new { title = "Call back" } } }),
        ["GET api/v1/capture/deals"] = Team(query: "?companyId={company}"),
        ["GET api/v1/ai/status"] = Team(),

        ["GET api/v1/companies"] = Team(),
        ["GET api/v1/companies/view-counts"] = Team(),
        ["GET api/v1/companies/tags"] = Team(),
        ["GET api/v1/companies/{id:guid}"] = Team(),
        ["GET api/v1/companies/{id:guid}/timeline"] = Team(),
        ["POST api/v1/companies"] = Team(Created, _ => new { name = "New Co" }),
        ["PUT api/v1/companies/{id:guid}"] = Team(body: _ => new { name = "Other Co", source = 7 }),
        ["PUT api/v1/companies/{id:guid}/status"] = Team(body: _ => new { status = 2 }),
        ["PUT api/v1/companies/{id:guid}/do-not-contact"] = Team(body: _ => new { doNotContact = true }),
        ["PUT api/v1/companies/{id:guid}/tags"] = Team(body: _ => new { tags = new[] { "a" } }),
        ["PUT api/v1/companies/{id:guid}/primary-contact"] = Team(body: w => new { personId = w.Person }),
        ["PUT api/v1/companies/{id:guid}/in-charge"] = Team(body: w => new { userId = w.Ana.Id }),
        ["GET api/v1/companies/{id:guid}/observation"] = Team(),
        ["PUT api/v1/companies/{id:guid}/observation"] = Team(body: _ => new { text = "New sign" }),
        ["POST api/v1/companies/{id:guid}/observation/still-true"] = Team(),
        ["DELETE api/v1/companies/{id:guid}"] = Managers(),

        ["GET api/v1/deals"] = Team(),
        ["GET api/v1/deals/board"] = Team(),
        ["GET api/v1/deals/{id:guid}"] = Team(),
        ["POST api/v1/deals"] = Team(Created, w => new { title = "Roof", companyId = w.Company }),
        ["PUT api/v1/deals/{id:guid}"] = Team(body: _ => new { title = "Other roof" }),
        ["PUT api/v1/deals/{id:guid}/stage"] = Team(body: _ => new { stage = 2 }),
        ["POST api/v1/deals/{id:guid}/won"] = Team(),
        ["POST api/v1/deals/{id:guid}/lost"] = Team(body: _ => new { reason = "Price" }),
        ["POST api/v1/deals/{id:guid}/reopen"] = Team(Conflict, _ => new { stage = 1 }, code: "deal_not_closed"),
        ["DELETE api/v1/deals/{id:guid}"] = Managers(),

        ["GET api/v1/emails/compose"] = Team(Conflict, query: "?companyId={company}", code: "mailbox_not_connected"),
        ["POST api/v1/emails"] = Team(Conflict, w => new { key = Guid.NewGuid(), companyId = w.Company, to = "c@x.example", subject = "Hi", body = "Hi" }, code: "mailbox_not_connected"),
        ["GET api/v1/emails/by-key/{key:guid}"] = Team(NotFound, code: "not_found"),
        ["GET api/v1/emails/unknown"] = Team(),
        ["GET api/v1/emails/{id:guid}"] = Team(NotFound, code: "not_found"),
        ["POST api/v1/emails/{id:guid}/was-sent"] = Team(NotFound, code: "not_found"),
        ["POST api/v1/emails/{id:guid}/send-again"] = Team(NotFound, _ => new { key = Guid.NewGuid() }, code: "not_found"),

        ["POST api/v1/import/companies/columns"] = Managers(_ => List()),
        ["POST api/v1/import/companies/preview"] = Managers(_ => List()),
        ["POST api/v1/import/companies/confirm"] = Managers(_ => List("0")),
        ["POST api/v1/import/companies/errors"] = Managers(_ => List()),

        ["GET api/v1/mailbox"] = Team(),
        ["GET api/v1/mailbox/suggestion"] = Team(query: "?email=made-up@gmail.com"),
        ["PUT api/v1/mailbox"] = Team(body: _ => new { fromName = "Ana", emailAddress = "ana@x.example", username = "ana", password = "p", smtpHost = "mail.x.example", smtpPort = 465, saveCopy = false, dailyLimit = 20 }),
        ["DELETE api/v1/mailbox"] = Team(),
        ["POST api/v1/mailbox/check"] = Team(Conflict, code: "mailbox_not_connected"),
        ["POST api/v1/mailbox/test"] = Team(Conflict, code: "mailbox_not_connected"),
        ["POST api/v1/mailbox/test-email"] = Team(Conflict, _ => new { key = Guid.NewGuid() }, code: "mailbox_not_connected"),

        ["GET api/v1/messages/context"] = Team(query: "?companyId={company}"),
        ["GET api/v1/messages/contact-check"] = Team(query: "?companyId={company}"),
        ["POST api/v1/messages/check"] = Team(body: w => new { companyId = w.Company, channel = 2, body = "Hi", wordsAnyway = true }),

        ["GET api/v1/people"] = Team(),
        ["GET api/v1/people/tags"] = Team(),
        ["GET api/v1/people/{id:guid}"] = Team(),
        ["POST api/v1/people"] = Team(Created, _ => new { name = "Milo" }),
        ["PUT api/v1/people/{id:guid}"] = Team(body: _ => new { name = "Milo", source = 7 }),
        ["PUT api/v1/people/{id:guid}/company"] = Team(body: w => new { companyId = w.Company }),
        ["DELETE api/v1/people/{id:guid}/company"] = Team(),
        ["PUT api/v1/people/{id:guid}/status"] = Team(HttpStatusCode.UnprocessableEntity, _ => new { status = 2 }, code: "status_from_company"),
        ["PUT api/v1/people/{id:guid}/do-not-contact"] = Team(body: _ => new { doNotContact = true }),
        ["PUT api/v1/people/{id:guid}/tags"] = Team(body: _ => new { tags = new[] { "a" } }),
        ["PUT api/v1/people/{id:guid}/in-charge"] = Team(HttpStatusCode.UnprocessableEntity, w => new { userId = w.Ana.Id }, code: "in_charge_from_company"),
        ["GET api/v1/people/{id:guid}/observation"] = Team(HttpStatusCode.UnprocessableEntity, code: "observation_from_company"),
        ["PUT api/v1/people/{id:guid}/observation"] = Team(HttpStatusCode.UnprocessableEntity, _ => new { text = "x" }, code: "observation_from_company"),
        ["POST api/v1/people/{id:guid}/observation/still-true"] = Team(HttpStatusCode.UnprocessableEntity, code: "observation_from_company"),
        ["DELETE api/v1/people/{id:guid}"] = Managers(),

        ["GET api/v1/replies/news"] = Team(),
        ["GET api/v1/replies/{id:guid}"] = Team(NotFound, code: "not_found"),
        ["POST api/v1/replies/{id:guid}/seen"] = Team(NotFound, code: "not_found"),
        ["PUT api/v1/replies/{id:guid}/contact"] = Team(NotFound, w => new { companyId = w.Company }, code: "not_found"),
        ["POST api/v1/replies/{id:guid}/person"] = Team(NotFound, _ => new { name = "Milo" }, code: "not_found"),
        ["POST api/v1/replies/{id:guid}/stop-writing"] = Team(NotFound, _ => new { stop = true }, code: "not_found"),
        ["POST api/v1/replies/{id:guid}/undo-opt-out"] = Team(NotFound, code: "not_found"),

        ["GET api/v1/tasks"] = Team(),
        ["GET api/v1/tasks/{id:guid}"] = Team(),
        ["POST api/v1/tasks"] = Team(Created, _ => new { title = "Call" }),
        ["PUT api/v1/tasks/{id:guid}/title"] = Team(body: _ => new { title = "Call them" }),
        ["PUT api/v1/tasks/{id:guid}/assigned-to"] = Team(body: w => new { userId = w.Ana.Id }),
        ["PUT api/v1/tasks/{id:guid}/due-on"] = Team(body: _ => new { dueOn = "2027-01-05" }),
        ["POST api/v1/tasks/{id:guid}/complete"] = Team(),
        ["POST api/v1/tasks/{id:guid}/reopen"] = Team(),
        ["DELETE api/v1/tasks/{id:guid}"] = OwnOnly(),

        ["GET api/v1/templates"] = Team(),
        ["GET api/v1/templates/{id:guid}"] = Team(),
        ["GET api/v1/templates/{id:guid}/message"] = Team(query: "?companyId={company}"),
        ["POST api/v1/templates/{id:guid}/draft"] = Team(Conflict, w => new { companyId = w.Company }, code: "ai_off"),
        ["POST api/v1/templates"] = Team(Created, _ => new { name = "T", channel = 2, body = "Hi" }),
        ["POST api/v1/templates/starters"] = Team(Conflict, code: "templates_exist"),
        ["PUT api/v1/templates/{id:guid}"] = Team(body: _ => new { name = "T", channel = 2, body = "Hi" }),
        ["DELETE api/v1/templates/{id:guid}"] = Team(NoContent),

        ["GET api/v1/today"] = Team(),
        ["GET api/v1/today/count"] = Team(),
        ["PUT api/v1/today/view"] = Team(NoContent, _ => new { everybody = true }),
        ["GET api/v1/today/getting-started"] = Team(),
        ["POST api/v1/today/snooze"] = Team(NotFound, _ => new { companyId = Guid.NewGuid(), reason = 1, untilOn = "2099-01-01" }, code: "not_found"),
        ["POST api/v1/today/no-reply-needed"] = Team(NotFound, w => new { companyId = w.Company, messageId = Guid.NewGuid() }, code: "not_found"),
        ["POST api/v1/today/undo-no-reply-needed"] = Team(NoContent, w => new { companyId = w.Company, doneUtc = "2026-12-01T10:00:00Z" }),
        ["POST api/v1/today/end-snooze"] = Team(NoContent, w => new { companyId = w.Company }),
        ["POST api/v1/today/skip"] = Team(body: w => new { companyId = w.Company }),
    };

    /// <summary>What the endpoints are called with. Everything was made by Sam, the manager.</summary>
    internal sealed record World(Member Sam, Member Ana, Guid Company, Guid Person, Guid Deal, Guid Task, Guid Activity, Guid Template, Guid Invite)
    {
        public Guid? Email { get; init; }

        public Guid? Reply { get; init; }

        public Guid IdFor(string route) => route.Split('/')[2] switch
        {
            "companies" => Company,
            "people" => Person,
            "deals" => Deal,
            "tasks" => Task,
            "activities" => Activity,
            "templates" => Template,
            "team" => route.Contains("invites") ? Invite : Ana.Id,
            "emails" => Email ?? Guid.NewGuid(),
            "replies" => Reply ?? Guid.NewGuid(),
            _ => Guid.NewGuid(),
        };
    }

    private IEnumerable<string> Endpoints() =>
        factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .SelectMany(e => (e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["ANY"]).Select(m => $"{m} {e.RoutePattern.RawText!.TrimStart('/')}"))
            .Distinct().Order();

    [Fact]
    public void Every_endpoint_has_a_rule()
    {
        var endpoints = Endpoints().ToList();
        Assert.True(endpoints.Count > 100, $"Only {endpoints.Count} endpoints found.");
        Assert.Equal([], endpoints.Except(Rules.Keys)); // new: decide who may use it, and add it to Rules
        Assert.Equal([], Rules.Keys.Except(endpoints)); // gone
    }

    [Fact]
    public async Task A_member_gets_exactly_what_the_rule_says()
    {
        var (sam, ana) = await TeamWorld.TeamAsync(factory);
        var wrong = new List<string>();
        var world = await WorldAsync(sam, ana);
        foreach (var (endpoint, rule) in Rules.Where(r => r.Value.Who != For.Anybody).OrderBy(r => !r.Key.StartsWith("GET ", StringComparison.Ordinal)))
        {
            // Reading changes nothing. Everything else gets records of its own, whatever the one before did.
            world = endpoint.StartsWith("GET ", StringComparison.Ordinal) ? world : await WorldAsync(sam, ana);
            var (status, code) = await CallAsync(ana.Api.Http, endpoint, rule, world);
            if (status != rule.Member || code != rule.Code)
            {
                wrong.Add($"{endpoint}: {(int)status} {code}, expected {(int)rule.Member} {rule.Code}");
            }
        }

        Assert.Equal([], wrong);
    }

    [Fact]
    public async Task A_manager_is_never_refused_for_their_role()
    {
        var (sam, ana) = await TeamWorld.TeamAsync(factory);
        var wrong = new List<string>();
        foreach (var (endpoint, rule) in Rules.Where(r => r.Value.Who is For.Managers or For.OwnOnly))
        {
            // Ana is removed by one of these; the next ones need her back.
            await sam.Api.SendAsync(HttpMethod.Post, $"/api/v1/team/members/{ana.Id}/bring-back");
            await sam.Api.SendAsync(HttpMethod.Put, $"/api/v1/team/members/{ana.Id}/role", new { role = "Member" });
            var (status, code) = await CallAsync(sam.Api.Http, endpoint, rule, await WorldAsync(sam, ana));

            // Not a refusal of the role; "bring back" and "confirm" find nothing to do here, which their own tests cover.
            if (status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or >= HttpStatusCode.InternalServerError)
            {
                wrong.Add($"{endpoint}: {(int)status} {code}");
            }
        }

        Assert.Equal([], wrong);
    }

    [Fact]
    public async Task Somebody_who_was_removed_is_refused_everywhere_on_the_next_request()
    {
        var (sam, ana) = await TeamWorld.TeamAsync(factory);
        var rosa = await TeamWorld.JoinAsync(factory, sam, "Rosa");
        var world = await WorldAsync(sam, ana);
        Assert.Equal(Ok, (await rosa.Api.Http.GetAsync("/api/v1/companies")).StatusCode);
        Assert.Equal(NoContent, (await sam.Api.SendAsync(HttpMethod.Post, $"/api/v1/team/members/{rosa.Id}/remove", new { })).StatusCode);

        var wrong = new List<string>();
        foreach (var (endpoint, rule) in Rules)
        {
            var (status, code) = await CallAsync(rosa.Api.Http, endpoint, rule, world);
            if (rule.Who == For.Anybody ? status != rule.Member || code != rule.Code : status != HttpStatusCode.Unauthorized)
            {
                wrong.Add($"{endpoint}: {(int)status} {code}");
            }
        }

        Assert.Equal([], wrong);
    }

    [Fact]
    public async Task Without_signing_in_only_the_few_open_endpoints_answer()
    {
        var (sam, ana) = await TeamWorld.TeamAsync(factory);
        var world = await WorldAsync(sam, ana);
        var wrong = new List<string>();
        foreach (var (endpoint, rule) in Rules)
        {
            var (status, code) = await CallAsync(factory.CreateBareClient(), endpoint, rule, world);
            if (rule.Who == For.Anybody ? status != rule.Member || code != rule.Code : status != HttpStatusCode.Unauthorized)
            {
                wrong.Add($"{endpoint}: {(int)status} {code}");
            }
        }

        Assert.Equal([], wrong);
    }

    internal static async Task<World> WorldAsync(Member sam, Member ana)
    {
        var company = await sam.Api.CreateCompanyAsync($"Cobblewick {Guid.NewGuid():N}");
        var person = sam.Api.CreatePersonAsync("Odette", company.Id);
        var deal = sam.Api.CreateDealAsync("Roof", company.Id);
        var task = sam.Api.CreateTaskAsync();
        var activity = sam.Api.LogAsync(ActivityType.Note, ActivityDirection.Internal, companyId: company.Id);
        var template = sam.Api.PostAsync<JsonElement>("/api/v1/templates", new { name = "T", channel = 2, body = "Hi" });
        var invite = sam.Api.SendOkAsync<InviteLinkDto>(HttpMethod.Post, "/api/v1/team/invites", new { email = Auth.AuthHttp.NewEmail(), role = "Member" });
        await Task.WhenAll(person, deal, task, activity, template, invite);
        await sam.Api.SendAsync(HttpMethod.Delete, $"/api/v1/team/invites/{(await invite).Invite.Id}"); // only its id matters, and 25 is the most
        return new World(
            sam, ana, company.Id, (await person).Id, (await deal).Id, (await task).Id, (await activity).Id, (await template).GetProperty("id").GetGuid(), (await invite).Invite.Id);
    }

    internal static async Task<(HttpStatusCode Status, string? Code)> CallAsync(HttpClient http, string endpoint, Rule rule, World world)
    {
        var (status, code, _) = await AskAsync(http, endpoint, rule, world);
        return (status, code);
    }

    internal static async Task<(HttpStatusCode Status, string? Code, string Text)> AskAsync(HttpClient http, string endpoint, Rule rule, World world)
    {
        var (method, route) = (endpoint.Split(' ')[0], endpoint.Split(' ')[1]);
        var url = "/" + (route.Contains('{') ? route.Replace("{id:guid}", world.IdFor(route).ToString()).Replace("{key:guid}", Guid.NewGuid().ToString()) : route)
            + rule.Query.Replace("{company}", world.Company.ToString());
        var body = rule.Body?.Invoke(world);
        using var request = new HttpRequestMessage(new HttpMethod(method), url)
        {
            Content = body as HttpContent ?? (body is null ? null : JsonContent.Create(body)),
        };
        var response = await http.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        var code = response.IsSuccessStatusCode || !text.StartsWith('{') || !JsonDocument.Parse(text).RootElement.TryGetProperty("code", out var c) ? null : c.GetString();
        return (response.StatusCode, code, text);
    }

    private static MultipartFormDataContent List(string? hash = null) => new TestFile("x.csv", Encoding.UTF8.GetBytes("Company\nNew Co\n")).Form(fileHash: hash);
}

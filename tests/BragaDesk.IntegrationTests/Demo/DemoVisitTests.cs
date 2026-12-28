using System.Net;
using System.Text;
using System.Text.Json;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Demo;
using BragaDesk.IntegrationTests.Auth;
using BragaDesk.IntegrationTests.Crm;
using BragaDesk.IntegrationTests.Import;

namespace BragaDesk.IntegrationTests.Demo;

/// <summary>What a visitor of the demo finds, may do and may not do.</summary>
public sealed class DemoVisitTests(DemoLab lab) : IClassFixture<DemoLab>
{
    [Fact]
    public async Task Looking_around_needs_one_press_and_shows_a_business_in_the_middle_of_its_work()
    {
        var sam = await Visitor.LookAroundAsync(lab.App, "Europe/Berlin");
        Assert.Equal("Sam Rivera", sam.Me.GetProperty("name").GetString());
        Assert.Equal("Owner", sam.Me.GetProperty("role").GetString());
        Assert.Equal(3, sam.Me.GetProperty("team").GetArrayLength());
        var demo = sam.Me.GetProperty("demo");
        Assert.InRange(demo.GetProperty("endsUtc").GetDateTime(), DateTime.UtcNow.AddHours(24).AddMinutes(-2), DateTime.UtcNow.AddHours(24));
        Assert.False(demo.GetProperty("canSignInAgain").GetBoolean());

        var today = await sam.Api.GetAsync<JsonElement>("/api/v1/today");
        var items = today.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal("Moonrise Bakery", items[0].GetProperty("name").GetString());
        Assert.True(items.Count >= 6, $"Only {items.Count} items on Today.");
        Assert.Contains(items, i => i.GetProperty("name").GetString() == "Harbor Street Cafe");

        var board = (await sam.Api.GetAsync<JsonElement>("/api/v1/deals/board")).ToString();
        foreach (var stage in new[] { DealStage.New, DealStage.Contacted, DealStage.Meeting, DealStage.ProposalSent, DealStage.Won, DealStage.Lost })
        {
            Assert.True((await sam.Api.GetAsync<JsonElement>($"/api/v1/deals?stage={(int)stage}")).GetProperty("totalCount").GetInt32() > 0, stage.ToString());
        }

        Assert.Contains("Sign over the door", board);
        Assert.Equal(25, (await sam.Api.GetAsync<JsonElement>("/api/v1/companies")).GetProperty("totalCount").GetInt32());
        var news = await sam.Api.GetAsync<JsonElement>("/api/v1/replies/news");
        Assert.Contains("Odette", news.ToString());

        // Ana called Leo yesterday.
        await using var db = lab.Open();
        var paperFox = await db.Companies.IgnoreQueryFilters().SingleAsync(c => c.AccountId == sam.Api.AccountId && c.Name == "Paper Fox Books");
        var check = (await sam.Api.GetAsync<JsonElement>($"/api/v1/messages/contact-check?companyId={paperFox.Id}")).ToString();
        Assert.Contains("Ana Torres called Leo yesterday", check);
        Assert.True(await db.Companies.IgnoreQueryFilters().AnyAsync(c => c.AccountId == sam.Api.AccountId && c.DoNotContact));

        // Nobody can sign in as somebody invented, not even with a link for a new password.
        var ana = await db.Users.SingleAsync(u => u.AccountId == sam.Api.AccountId && u.Name == "Ana Torres");
        Assert.Equal(HttpStatusCode.Unauthorized, (await AuthHttp.LoginAsync(lab.App.CreateBareClient(), ana.Email!)).StatusCode);
        await HttpAssert.ProblemAsync(await sam.Api.SendAsync(HttpMethod.Post, $"/api/v1/team/members/{ana.Id}/reset-link"), HttpStatusCode.Conflict, "not_in_demo");
    }

    [Theory]
    [InlineData("2027-03-14T04:20:00Z")] // 00:20 in New York, on the day the clocks go forward
    [InlineData("2027-01-04T12:05:00Z")] // 07:05
    [InlineData("2027-07-09T21:00:00Z")]
    [InlineData("2027-01-01T04:59:00Z")] // 23:59 on December 31
    public async Task The_story_is_always_fresh_and_never_from_the_future(string now)
    {
        using var own = new DemoLab();
        var utc = DateTime.Parse(now, null, System.Globalization.DateTimeStyles.AdjustToUniversal);
        own.App.Clock.Set(utc);
        var sam = await Visitor.LookAroundAsync(own.App);
        await using var db = own.Open();
        var today = AccountCalendar.Today(utc, "America/New_York");
        var log = await db.Activities.IgnoreQueryFilters().ToListAsync();
        Assert.All(log, a => Assert.InRange(a.OccurredUtc, utc.AddDays(-40), utc));
        Assert.All(log, a => Assert.True(a.CreatedUtc <= utc));
        var reply = await db.ReceivedEmails.IgnoreQueryFilters().SingleAsync();
        Assert.Equal(today, AccountCalendar.Today(reply.OccurredUtc, "America/New_York"));
        Assert.Contains(await db.Deals.IgnoreQueryFilters().ToListAsync(), d => d.IsOpen && d.ExpiresOn == today.AddDays(1));
        var first = (await sam.Api.GetAsync<JsonElement>("/api/v1/today")).GetProperty("items")[0];
        Assert.Equal("Moonrise Bakery", first.GetProperty("name").GetString());
    }

    [Fact]
    public async Task An_account_of_their_own_with_sample_data_or_empty_lasts_seven_days_and_can_invite()
    {
        foreach (var withSampleData in new[] { true, false })
        {
            var email = AuthHttp.NewEmail();
            var pat = await Visitor.RegisterAsync(lab.App, withSampleData, email);
            var demo = pat.Me.GetProperty("demo");
            Assert.InRange(demo.GetProperty("endsUtc").GetDateTime(), DateTime.UtcNow.AddDays(7).AddMinutes(-2), DateTime.UtcNow.AddDays(7));
            Assert.True(demo.GetProperty("canSignInAgain").GetBoolean());
            Assert.Equal(withSampleData, demo.GetProperty("hasSampleData").GetBoolean());
            Assert.Equal("Pat's Shop", pat.Me.GetProperty("accountName").GetString());
            Assert.Equal(withSampleData ? 25 : 0, (await pat.Api.GetAsync<JsonElement>("/api/v1/companies")).GetProperty("totalCount").GetInt32());
            Assert.Equal(HttpStatusCode.OK, (await AuthHttp.LoginAsync(lab.App.CreateBareClient(), email)).StatusCode);

            var invite = await pat.Api.SendOkAsync<JsonElement>(HttpMethod.Post, "/api/v1/team/invites", new { email = AuthHttp.NewEmail(), role = "Member" });
            var joined = await lab.App.CreateBareClient().PostAsJsonAsync(
                "/api/v1/auth/invite/accept", new { token = invite.GetProperty("token").GetString(), name = "Robin", password = AuthHttp.StrongPassword });
            joined.EnsureSuccessStatusCode();
            var robin = CrmApi.ForToken(lab.App, await AuthHttp.AccessTokenAsync(joined), pat.Api.AccountId);
            Assert.Equal(2, (await robin.GetAsync<JsonElement>("/api/v1/mailbox")).GetProperty("state").GetInt32()); // the pretend one
            Assert.Equal(
                demo.GetProperty("endsUtc").GetDateTime(),
                (await robin.GetAsync<JsonElement>("/api/v1/auth/me")).GetProperty("demo").GetProperty("endsUtc").GetDateTime());
        }
    }

    [Fact]
    public async Task The_normal_form_is_closed_and_a_weak_password_leaves_nothing_behind()
    {
        var client = lab.App.CreateBareClient();
        await HttpAssert.ProblemAsync(await AuthHttp.RegisterAsync(client, AuthHttp.NewEmail()), HttpStatusCode.NotFound, "not_found");
        using var own = new DemoLab();
        var form = new { email = AuthHttp.NewEmail(), password = "weak", name = "Pat", accountName = "Pat", withSampleData = true };
        await HttpAssert.ProblemAsync(await Visitor.PostAsync(own.App.CreateBareClient(), "register", form), HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.Equal(0, await own.CountAsync("Accounts"));
    }

    [Fact]
    public async Task An_account_that_has_ended_is_refused_at_once_also_before_it_is_deleted()
    {
        using var own = new DemoLab();
        var email = AuthHttp.NewEmail();
        var pat = await Visitor.RegisterAsync(own.App, withSampleData: false, email);
        var invite = await pat.Api.SendOkAsync<JsonElement>(HttpMethod.Post, "/api/v1/team/invites", new { email = AuthHttp.NewEmail(), role = "Member" });
        Assert.Equal(HttpStatusCode.OK, (await pat.Api.Http.GetAsync("/api/v1/today")).StatusCode);

        // The cleaning is not woken by this, so everything is still there.
        own.App.Clock.Set(DateTime.UtcNow.AddDays(7).AddMinutes(1));
        Assert.Equal(HttpStatusCode.Unauthorized, (await pat.Api.Http.GetAsync("/api/v1/today")).StatusCode);
        var client = own.App.CreateBareClient();
        await HttpAssert.ProblemAsync(await AuthHttp.RefreshAsync(client, pat.RefreshToken), HttpStatusCode.Unauthorized, "auth.demo_ended");
        // A second time too: another tab, or the page that was loaded again, hears the same.
        await HttpAssert.ProblemAsync(await AuthHttp.RefreshAsync(client, pat.RefreshToken), HttpStatusCode.Unauthorized, "auth.demo_ended");
        await HttpAssert.ProblemAsync(await AuthHttp.LoginAsync(client, email), HttpStatusCode.Unauthorized, "auth.demo_ended");
        await HttpAssert.ProblemAsync(await AuthHttp.LoginAsync(client, email, "Wrong-Passw0rd-Here"), HttpStatusCode.Unauthorized, "auth.invalid_credentials");
        var accept = new { token = invite.GetProperty("token").GetString(), name = "Robin", password = AuthHttp.StrongPassword };
        await HttpAssert.ProblemAsync(await client.PostAsJsonAsync("/api/v1/auth/invite/accept", accept), HttpStatusCode.NotFound, "auth.link_not_valid");
        Assert.Equal(1, await own.CountAsync("Accounts"));
    }

    [Fact]
    public async Task Email_is_only_pretend_and_nobody_can_type_a_mailbox_password()
    {
        var sam = await Visitor.LookAroundAsync(lab.App);
        await using var db = lab.Open();
        var ida = await db.People.IgnoreQueryFilters().SingleAsync(p => p.AccountId == sam.Api.AccountId && p.Name == "Ida Wren");
        var sent = await sam.Api.SendOkAsync<JsonElement>(HttpMethod.Post, "/api/v1/emails", new
        {
            key = Guid.NewGuid(), companyId = ida.CompanyId, personId = ida.Id, to = ida.Email, subject = "Your menu board", body = "Hi Ida, does Tuesday work?",
        });
        Assert.Equal((int)EmailStatus.Sent, sent.GetProperty("status").GetInt32());
        Assert.True(await db.Activities.IgnoreQueryFilters().AnyAsync(a => a.AccountId == sam.Api.AccountId && a.Summary == "Sent an email: Your menu board"));

        var mailbox = new
        {
            fromName = "Sam", emailAddress = "made-up@x.example", username = "made-up", password = "do-not-keep-this", smtpHost = "mail.x.example", smtpPort = 465, saveCopy = false, dailyLimit = 20,
        };
        foreach (var (method, url, body) in new (HttpMethod, string, object?)[]
        {
            (HttpMethod.Put, "/api/v1/mailbox", mailbox), (HttpMethod.Delete, "/api/v1/mailbox", null), (HttpMethod.Post, "/api/v1/mailbox/test", null),
            (HttpMethod.Post, "/api/v1/mailbox/check", null), (HttpMethod.Post, "/api/v1/mailbox/test-email", new { key = Guid.NewGuid() }),
            (HttpMethod.Get, "/api/v1/mailbox/suggestion?email=made-up@gmail.com", null),
        })
        {
            await HttpAssert.ProblemAsync(await sam.Api.SendAsync(method, url, body), HttpStatusCode.Conflict, "not_in_demo");
        }

        Assert.Equal([DemoMailVault.NoPassword], await db.Mailboxes.IgnoreQueryFilters().Select(m => m.ProtectedPassword!).Distinct().ToListAsync());
    }

    [Fact]
    public async Task The_AI_knows_its_examples_and_nothing_else_and_costs_nothing()
    {
        var sam = await Visitor.LookAroundAsync(lab.App);
        var status = await sam.Api.GetAsync<JsonElement>("/api/v1/ai/status");
        Assert.Equal(1, status.GetProperty("state").GetInt32());
        var examples = status.GetProperty("examples").EnumerateArray().Select(e => e.GetString()!).ToList();
        Assert.Equal(3, examples.Count);
        foreach (var text in examples)
        {
            var proposal = await sam.Api.SendOkAsync<JsonElement>(HttpMethod.Post, "/api/v1/capture/propose", new { text });
            Assert.Equal((int)Domain.Capture.ContactState.Found, proposal.GetProperty("contact").GetProperty("state").GetInt32());
            Assert.Equal(1, proposal.GetProperty("reading").GetProperty("tasks").GetArrayLength());
            Assert.NotEqual(JsonValueKind.Null, proposal.GetProperty("reading").GetProperty("tasks")[0].GetProperty("due").GetProperty("on").ValueKind);
        }

        await HttpAssert.ProblemAsync(await sam.Api.SendAsync(HttpMethod.Post, "/api/v1/capture/propose", new { text = "Talked to Odette" }), HttpStatusCode.Conflict, "demo_examples_only");

        // Every starter template gets a prepared draft that passes the checks of a real one.
        await using var db = lab.Open();
        var ida = await db.People.IgnoreQueryFilters().SingleAsync(p => p.AccountId == sam.Api.AccountId && p.Name == "Odette Marsh");
        var templates = await db.MessageTemplates.IgnoreQueryFilters().Where(t => t.AccountId == sam.Api.AccountId).ToListAsync();
        Assert.Equal(4, templates.Count);
        foreach (var template in templates)
        {
            var draft = await sam.Api.SendOkAsync<JsonElement>(HttpMethod.Post, $"/api/v1/templates/{template.Id}/draft", new { personId = ida.Id });
            Assert.True(draft.GetProperty("isDraft").GetBoolean(), template.Name);
        }

        Assert.Equal(0, await db.AiUsages.IgnoreQueryFilters().CountAsync());
    }

    [Fact]
    public async Task When_the_demo_is_full_it_says_so_kindly_and_an_ended_account_makes_room()
    {
        using var own = new DemoLab();
        var app = own.Start(isDemo: true, ("Demo:MaxAccounts", "2"));
        await Visitor.LookAroundAsync(app);
        var others = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Visitor.PostAsync(app.CreateBareClient(), "look-around", new { })));
        Assert.Single(others, a => a.IsSuccessStatusCode); // also when they press in the same moment
        var full = await HttpAssert.ProblemAsync(await Visitor.PostAsync(app.CreateBareClient(), "register", Visitor.Form(AuthHttp.NewEmail(), false)), HttpStatusCode.Conflict, "demo_full");
        Assert.Contains("try again later", full.GetProperty("detail").GetString());
        await own.RunAsync("""UPDATE "Accounts" SET "EndsUtc" = now() - interval '1 minute' WHERE "Id" = (SELECT "Id" FROM "Accounts" LIMIT 1)""");
        await Visitor.LookAroundAsync(app);
    }

    [Fact]
    public async Task Each_button_has_its_own_limit_for_each_visitor_address()
    {
        using var own = new DemoLab();
        var app = own.Start(isDemo: true, ("Demo:LookAroundPerHour", "2"), ("Demo:RegisterPerHour", "1"));
        var client = app.CreateBareClient();
        Task<HttpResponseMessage> LookAsync(string from) => Visitor.PostAsync(client, "look-around", new { }, from);
        Assert.Equal(HttpStatusCode.OK, (await LookAsync("203.0.113.1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LookAsync("203.0.113.1")).StatusCode);
        var refused = await LookAsync("203.0.113.1");
        Assert.True(refused.Headers.RetryAfter!.Delta > TimeSpan.FromMinutes(5));
        var problem = await HttpAssert.ProblemAsync(refused, HttpStatusCode.TooManyRequests, "rate_limited");
        Assert.Contains("in the last hour", problem.GetProperty("detail").GetString());
        Assert.Equal(HttpStatusCode.OK, (await LookAsync("203.0.113.2")).StatusCode);

        // The other button still works from there, once.
        Task<HttpResponseMessage> RegisterAsync() => Visitor.PostAsync(client, "register", Visitor.Form(AuthHttp.NewEmail(), false), "203.0.113.1");
        Assert.Equal(HttpStatusCode.OK, (await RegisterAsync()).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await RegisterAsync()).StatusCode);
    }

    [Fact]
    public async Task People_and_imports_have_smaller_limits_and_the_screens_know_them()
    {
        var pat = await Visitor.RegisterAsync(lab.App, withSampleData: false);
        var numbers = (await pat.Api.GetAsync<JsonElement>("/api/v1/account/settings/help-numbers")).ToString();
        Assert.Contains("200", numbers);
        Assert.Equal(10, (await pat.Api.GetAsync<JsonElement>("/api/v1/team")).GetProperty("maxPeople").GetInt32());
        for (var i = 0; i < 9; i++)
        {
            await pat.Api.SendOkAsync<JsonElement>(HttpMethod.Post, "/api/v1/team/invites", new { email = AuthHttp.NewEmail(), role = "Member" });
        }

        await HttpAssert.ProblemAsync(
            await pat.Api.SendAsync(HttpMethod.Post, "/api/v1/team/invites", new { email = AuthHttp.NewEmail(), role = "Member" }), HttpStatusCode.Conflict, "team_full");

        static TestFile Rows(string name, int count) =>
            new("list.csv", Encoding.UTF8.GetBytes("Company\n" + string.Concat(Enumerable.Range(1, count).Select(i => $"{name} {i}\n"))));
        var tooLong = await HttpAssert.ProblemAsync(await pat.Api.PreviewImportAsync(Rows("Row", 201)), HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.Contains("200", tooLong.GetProperty("detail").GetString());

        // 200 fit; the next 200 would be 400 companies, and then none of them is saved.
        await pat.Api.ImportAsync(Rows("First", 200));
        var second = Rows("Second", 200);
        var preview = await pat.Api.ReportAsync(await pat.Api.PreviewImportAsync(second));
        var refused = await HttpAssert.ProblemAsync(await pat.Api.ConfirmImportAsync(second, preview.FileHash), HttpStatusCode.Conflict, "demo_limit");
        Assert.Contains("300 companies", refused.GetProperty("detail").GetString());
        Assert.Equal(200, (await pat.Api.GetAsync<JsonElement>("/api/v1/companies")).GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task Whatever_can_be_created_without_end_has_a_limit_that_counts_deleted_ones()
    {
        await using var db = lab.Open();
        var owned = db.Model.GetEntityTypes().Select(e => e.ClrType).Where(t => typeof(IAccountOwned).IsAssignableFrom(t)).Select(t => t.Name).Order();

        // A new table: give it a limit in DemoRowLimits, or say there why it needs none.
        Assert.Equal(owned, DemoRowLimits.Limits.Keys.Concat(DemoRowLimits.Unlimited.Keys).Select(t => t.Name).Order());

        var pat = await Visitor.RegisterAsync(lab.App, withSampleData: false);
        var id = pat.Api.AccountId;
        db.AddRange(Enumerable.Range(0, DemoLimits.Tasks - 1).Select(i => TaskItem.Create(id, $"Task {i}", null)));
        await db.SaveChangesAsync();
        var last = await pat.Api.CreateTaskAsync();
        Assert.True((await pat.Api.SendAsync(HttpMethod.Delete, $"/api/v1/tasks/{last.Id}")).IsSuccessStatusCode);
        await HttpAssert.ProblemAsync(await pat.Api.SendAsync(HttpMethod.Post, "/api/v1/tasks", new { title = "One more" }), HttpStatusCode.Conflict, "demo_limit");

        // Every kind is really counted.
        foreach (var type in DemoRowLimits.Limits.Keys)
        {
            Assert.NotNull(db.Model.FindEntityType(type));
        }
    }
}

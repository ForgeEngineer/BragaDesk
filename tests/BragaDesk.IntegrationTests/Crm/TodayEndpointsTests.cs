using Activity = BragaDesk.Domain.Entities.Activity;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Features.Auth;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Demo;
using BragaDesk.Application.Features.People;
using BragaDesk.Application.Features.Tasks;
using BragaDesk.Application.Features.Today;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Today;
using BragaDesk.Infrastructure.Persistence.Migrations;
using BragaDesk.Infrastructure.Persistence.Repositories;
using BragaDesk.Infrastructure.Places;
using BragaDesk.IntegrationTests.Import;
using BragaDesk.IntegrationTests.Persistence;
using BragaDesk.IntegrationTests.Postgres;
using System.Net;
using Xunit.Abstractions;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Crm;

/// <summary>Today over HTTP. The clock stands at 10 am in New York on Wednesday, December 16, 2026, unless a test moves it.</summary>
public sealed class TodayEndpointsTests : IClassFixture<BragaDeskApiFactory>
{
    private const string Url = "/api/v1/today";
    private static readonly DateOnly Wednesday = new(2026, 12, 16);
    private static readonly DateTime Now = new(2026, 12, 16, 15, 0, 0, DateTimeKind.Utc);

    private readonly BragaDeskApiFactory factory;
    private readonly ITestOutputHelper output;

    public TodayEndpointsTests(BragaDeskApiFactory factory, ITestOutputHelper output)
    {
        (this.factory, this.output) = (factory, output);
        factory.Clock.Set(Now);
    }

    private static Task<TodayDto> TodayAsync(CrmApi api, string query = "") => api.GetAsync<TodayDto>(Url + query);

    private static async Task<string[]> NamesAsync(CrmApi api) => (await TodayAsync(api)).Items.Select(i => i.Name).ToArray();

    [Fact]
    public async Task One_call_has_the_whole_page()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var acme = await api.CreateCompanyAsync("Acme", new { phone = "704-555-0100" });
        var mike = await api.CreatePersonAsync("Mike (Michael) Jones", acme.Id, new { email = "mike@acme.example" });
        await api.CreateDealAsync("Roof", acme.Id, mike.Id, new { value = 9200m, expiresOn = Wednesday });
        await api.LogAsync(companyId: acme.Id, occurredUtc: Now.AddDays(-2));
        var beta = await api.CreateCompanyAsync("Beta");
        await api.LogAsync(ActivityType.Email, ActivityDirection.Inbound, companyId: beta.Id, occurredUtc: Now.AddDays(-1));
        await api.CreateTaskAsync("Pay the insurance", Wednesday.AddDays(-1));
        await api.CreateCompanyAsync("Fresh");

        var today = await TodayAsync(api);

        Assert.Equal((Wednesday, 3), (today.Today, today.Total));
        Assert.StartsWith("Good morning, ", today.Greeting);
        Assert.Equal("3 things need you today · $9,200 is waiting on them. Start with Beta: they contacted you yesterday.", today.Headline);
        Assert.Equal(["Beta", "Acme", "Pay the insurance"], today.Items.Select(i => i.Name));
        Assert.Equal((TodayReason.Replied, ActivityType.Email), (today.Items[0].Reasons[0].Reason, today.Items[0].Reasons[0].RepliedBy));

        var quote = today.Items[1];
        Assert.Equal([TodayReason.QuoteExpired, TodayReason.DealNeedsAttention], quote.Reasons.Select(r => r.Reason));
        Assert.Equal(("704-555-0100", "mike@acme.example", true), (quote.Company!.Phone, quote.Person!.Email, quote.CanContact));
        Assert.Equal((null, null, false), (today.Items[2].Company, today.Items[2].Person, today.Items[2].CanContact));

        Assert.Equal((5, 0, false, 1), (today.NewContacts!.Daily, today.NewContacts.MadeToday, today.NewContacts.DoneForToday, today.NewContacts.Remaining));
        Assert.Equal(["Fresh"], today.NewContacts.Companies.Select(c => c.Name));
        Assert.Equal("This week: 1 touch · 1 reply · $9,200 open · 0 won", today.Week);

        Assert.Equal(3, (await api.GetAsync<TodayCountDto>($"{Url}/count")).Count);
        var one = await TodayAsync(api, "?take=1");
        Assert.Equal((3, 1, today.Headline), (one.Total, one.Items.Count, one.Headline));
        await ProblemAsync(await api.Http.GetAsync($"{Url}?take=0"), HttpStatusCode.UnprocessableEntity, "validation_failed");
    }

    [Theory]
    [InlineData("2026-12-16T16:59:00Z", "Good morning")]
    [InlineData("2026-12-16T17:00:00Z", "Good afternoon")]
    [InlineData("2026-12-16T22:00:00Z", "Good evening")]
    [InlineData("2026-12-17T04:59:00Z", "Good evening")] // still Wednesday in New York
    public async Task The_greeting_follows_the_accounts_clock(string utc, string greeting)
    {
        factory.Clock.Set(DateTime.Parse(utc).ToUniversalTime());
        var today = await TodayAsync(await CrmApi.SignUpAsync(factory));

        Assert.StartsWith(greeting + ", ", today.Greeting);
        Assert.Equal((Wednesday, null, 0), (today.Today, today.Headline, today.Items.Count));
    }

    [Fact]
    public async Task Two_accounts_never_mix()
    {
        var me = await CrmApi.SignUpAsync(factory);
        var them = await CrmApi.SignUpAsync(factory);
        foreach (var (api, name) in new[] { (me, "Mine"), (them, "Theirs") })
        {
            var company = await api.CreateCompanyAsync(name);
            var person = await api.CreatePersonAsync(name + " person");
            await api.LogAsync(companyId: company.Id, occurredUtc: Now.AddDays(-9));
            await api.LogAsync(direction: ActivityDirection.Inbound, personId: person.Id, occurredUtc: Now.AddDays(-1));
            await api.CreateDealAsync(name + " deal", company.Id, extra: new { value = 100m });
            await api.CreateTaskAsync(name + " task", Wednesday);
            await api.CreateCompanyAsync(name + " new");
        }

        foreach (var (api, name, other) in new[] { (me, "Mine", "Theirs"), (them, "Theirs", "Mine") })
        {
            var json = await api.Http.GetStringAsync(Url);
            Assert.DoesNotContain(other, json);
            Assert.Equal([$"{name} person", $"{name} task", name], await NamesAsync(api));
            var today = await TodayAsync(api);
            Assert.Contains("· $100 is waiting", today.Headline);
            Assert.Equal("This week: 0 touches · 1 reply · $100 open · 0 won", today.Week);
            Assert.Equal([$"{name} new"], today.NewContacts!.Companies.Select(c => c.Name));
        }
    }

    [Fact]
    public async Task Do_not_contact_and_not_interested_are_left_out_except_for_the_users_own_tasks()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var stop = await api.CreateCompanyAsync("Stop");
        var never = await api.CreateCompanyAsync("Never");
        foreach (var id in new[] { stop.Id, never.Id })
        {
            await api.PostAsync<ActivityWithFollowUpDto>("/api/v1/activities/with-follow-up", new
            {
                type = ActivityType.Call, direction = ActivityDirection.Outbound, summary = "Called", companyId = id, occurredUtc = Now.AddDays(-9), followUpOn = Wednesday,
            });
        }

        Assert.Equal(["Never", "Stop"], (await NamesAsync(api)).Order());
        await api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{stop.Id}/do-not-contact", new { doNotContact = true });
        await api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{never.Id}/status", new { status = RelationshipStatus.NotInterested });
        Assert.Empty(await NamesAsync(api));

        await api.CreateTaskAsync("Last invoice", Wednesday, stop.Id);
        var item = Assert.Single((await TodayAsync(api)).Items);
        Assert.Equal(("Stop", false, 1), (item.Name, item.CanContact, item.Reasons.Count));
    }

    [Fact]
    public async Task A_snooze_moves_the_tasks_too_and_undo_puts_everything_back()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var acme = await api.CreateCompanyAsync("Acme");
        await api.CreateDealAsync("Roof", acme.Id);
        var task = await api.CreateTaskAsync("Call", Wednesday.AddDays(-2), acme.Id);
        var body = new { companyId = acme.Id, reason = TodayReason.TaskOverdue, untilOn = Wednesday.AddDays(3), taskIds = new[] { task.Id } };

        await ProblemAsync(await api.SendAsync(HttpMethod.Post, $"{Url}/snooze", new { companyId = acme.Id, reason = 3, untilOn = Wednesday }), HttpStatusCode.UnprocessableEntity, "validation_failed");
        await ProblemAsync(await api.SendAsync(HttpMethod.Post, $"{Url}/snooze", new { reason = 3, untilOn = Wednesday.AddDays(1) }), HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.Single(await NamesAsync(api));

        Assert.Equal(body.untilOn, (await api.SendOkAsync<SnoozedDto>(HttpMethod.Post, $"{Url}/snooze", body)).UntilOn);
        Assert.Empty(await NamesAsync(api));
        Assert.Equal(body.untilOn, (await api.GetAsync<TaskDto>($"/api/v1/tasks/{task.Id}")).DueOn);

        await api.SendAsync(HttpMethod.Post, $"{Url}/end-snooze", new { companyId = acme.Id, tasks = new[] { new { id = task.Id, dueOn = task.DueOn } } });
        var back = Assert.Single((await TodayAsync(api)).Items);
        Assert.Equal((TodayReason.TaskOverdue, task.DueOn), (back.Reasons[0].Reason, back.Reasons[0].TaskDueOn));

        // Again: the same row changes; and it is back by itself on its day.
        await api.SendOkAsync<SnoozedDto>(HttpMethod.Post, $"{Url}/snooze", body);
        Assert.Empty(await NamesAsync(api));
        factory.Clock.Set(Now.AddDays(3));
        Assert.Single(await NamesAsync(api));
    }

    [Fact]
    public async Task A_reply_ends_a_snooze_early()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var ana = await api.CreatePersonAsync("Ana");
        await api.LogAsync(personId: ana.Id, occurredUtc: Now.AddDays(-9));
        await api.SendOkAsync<SnoozedDto>(HttpMethod.Post, $"{Url}/snooze", new { personId = ana.Id, reason = TodayReason.FollowUpDue, untilOn = Wednesday.AddDays(7) });
        Assert.Empty(await NamesAsync(api));

        await api.LogAsync(ActivityType.Email, ActivityDirection.Inbound, personId: ana.Id, occurredUtc: Now);

        Assert.Equal(TodayReason.Replied, Assert.Single((await TodayAsync(api)).Items).Reasons[0].Reason);
    }

    [Fact]
    public async Task The_daily_number_counts_what_was_done_and_more_can_be_asked_for()
    {
        var api = await CrmApi.SignUpAsync(factory);
        await SettingsAsync(api, new { dailyNewContacts = 2 });
        for (var i = 0; i < 6; i++)
        {
            await api.CreateCompanyAsync($"Co {i}");
        }

        var best = await api.CreateCompanyAsync("Zed");
        var zoe = await api.CreatePersonAsync("Zoe", best.Id, new { phone = "704-555-0100" });
        await api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{best.Id}/primary-contact", new { personId = zoe.Id });

        var first = (await TodayAsync(api)).NewContacts!;
        Assert.Equal(["Zed", "Co 0"], first.Companies.Select(c => c.Name)); // best to contact first
        await api.LogAsync(companyId: first.Companies[0].Id, occurredUtc: Now);
        Assert.Equal(["Co 0"], (await TodayAsync(api)).NewContacts!.Companies.Select(c => c.Name));
        await api.LogAsync(companyId: first.Companies[1].Id, occurredUtc: Now);

        var done = (await TodayAsync(api)).NewContacts!;
        Assert.Equal((2, true, 0, 5), (done.MadeToday, done.DoneForToday, done.Companies.Count, done.Remaining));
        Assert.Equal(5, (await TodayAsync(api, "?moreNewContacts=5")).NewContacts!.Companies.Count);

        factory.Clock.Set(Now.AddDays(1));
        Assert.Equal(2, (await TodayAsync(api)).NewContacts!.Companies.Count);

        await SettingsAsync(api, new { dailyNewContacts = 0 });
        Assert.Null((await TodayAsync(api)).NewContacts);
    }

    [Fact]
    public async Task Suggestions_follow_the_focus_tags_and_leave_out_whoever_is_not_new()
    {
        var api = await CrmApi.SignUpAsync(factory);
        await api.ImportAsync(ImportFiles.Seed("maple-county-prospects.xlsx"), "juniper county"); // import notes are not contact
        await SettingsAsync(api, new { dailyNewContacts = 25, focusTags = new[] { "Hilltop", "riverside" } });
        var west = await api.CreateCompanyAsync("West", new { tags = new[] { "hilltop" } });
        await api.CreateCompanyAsync("East", new { tags = new[] { "riverside", "roofing" } });
        await api.CreateCompanyAsync("Not a fit", new { tags = new[] { "riverside" }, status = RelationshipStatus.NotInterested });
        await api.CreateCompanyAsync("A customer", new { tags = new[] { "riverside" }, status = RelationshipStatus.Customer });
        await api.CreateTaskAsync("Call", Wednesday, (await api.CreateCompanyAsync("On the list", new { tags = new[] { "riverside" } })).Id);

        var suggested = (await TodayAsync(api)).NewContacts!;
        Assert.Equal((["East", "West"], ["hilltop", "riverside"]), (suggested.Companies.Select(c => c.Name).ToArray(), suggested.FocusTags.ToArray()), new Pairs());

        // Skip for now: 30 days.
        Assert.Equal(Wednesday.AddDays(30), (await api.SendOkAsync<SnoozedDto>(HttpMethod.Post, $"{Url}/skip", new { companyId = west.Id })).UntilOn);
        Assert.Equal(["East"], (await TodayAsync(api)).NewContacts!.Companies.Select(c => c.Name));
        factory.Clock.Set(Now.AddDays(30));
        Assert.Contains("West", (await TodayAsync(api)).NewContacts!.Companies.Select(c => c.Name));

        await SettingsAsync(api, new { focusTags = Array.Empty<string>() });
        var everyone = (await TodayAsync(api)).NewContacts!;
        Assert.True(everyone.Companies.Count > 6);
        Assert.Empty(everyone.FocusTags);
    }

    [Fact]
    public async Task Asked_not_to_be_contacted_closes_the_follow_ups_and_nothing_else()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var acme = await api.CreateCompanyAsync("Acme");
        var mike = await api.CreatePersonAsync("Mike", acme.Id);
        var eve = await api.CreatePersonAsync("Eve", acme.Id);
        async Task<Guid> FollowUpAsync(Guid personId) => (await api.PostAsync<ActivityWithFollowUpDto>("/api/v1/activities/with-follow-up", new
        {
            type = ActivityType.Call, direction = ActivityDirection.Outbound, summary = "Called", companyId = acme.Id, personId, followUpTitle = "Try again",
        })).FollowUp.Id;
        var (mikes, eves) = (await FollowUpAsync(mike.Id), await FollowUpAsync(eve.Id));
        var own = await api.CreateTaskAsync("Send the invoice", Wednesday, acme.Id, mike.Id);
        async Task<bool> OpenAsync(Guid id) => !(await api.GetAsync<TaskDto>($"/api/v1/tasks/{id}")).IsCompleted;

        // Only Mike.
        var one = await api.PostAsync<OptOutDto>("/api/v1/activities/opt-out", new { type = ActivityType.Email, summary = "Asked not to be contacted", companyId = acme.Id, personId = mike.Id });
        Assert.Equal((ActivityDirection.Inbound, 1), (one.Activity.Direction, one.ClosedFollowUps));
        Assert.True((await api.GetAsync<PersonDto>($"/api/v1/people/{mike.Id}")).DoNotContact);
        Assert.False((await api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{acme.Id}")).Company.DoNotContact);
        Assert.Equal((false, true, true), (await OpenAsync(mikes), await OpenAsync(eves), await OpenAsync(own.Id)));

        // Then the whole company, through Eve.
        var all = await api.PostAsync<OptOutDto>("/api/v1/activities/opt-out", new { type = ActivityType.Call, summary = "Nobody here", personId = eve.Id, wholeCompany = true });
        Assert.Equal(1, all.ClosedFollowUps);
        Assert.True((await api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{acme.Id}")).Company.DoNotContact);
        Assert.Equal((false, true), (await OpenAsync(eves), await OpenAsync(own.Id)));

        await ProblemAsync(
            await api.SendAsync(HttpMethod.Post, "/api/v1/activities/opt-out", new { type = ActivityType.Note, summary = "x", companyId = acme.Id }),
            HttpStatusCode.UnprocessableEntity, "validation_failed");
    }

    [Fact]
    public async Task People_never_contacted_do_not_need_a_next_step()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var fresh = await api.CreatePersonAsync("Fresh");
        var called = await api.CreatePersonAsync("Called");
        await api.LogAsync(personId: called.Id);
        var selling = await api.CreatePersonAsync("Selling");
        await api.CreateDealAsync("Roof", personId: selling.Id);
        var planned = await api.CreatePersonAsync("Planned");
        await api.LogAsync(personId: planned.Id);
        await api.CreateTaskAsync("Call", null, personId: planned.Id);

        var list = (await api.GetAsync<PagedResult<PersonDto>>("/api/v1/people")).Items.ToDictionary(p => p.Id, p => p.NeedsNextStep);
        Assert.Equal((false, true, true, false), (list[fresh.Id], list[called.Id], list[selling.Id], list[planned.Id]));
        foreach (var (id, needs) in list)
        {
            Assert.Equal(needs, (await api.GetAsync<PersonDto>($"/api/v1/people/{id}")).NeedsNextStep);
        }
    }

    [Fact]
    public async Task The_migration_marks_the_reminders_made_with_a_contact_and_no_other_task()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var acme = await api.CreateCompanyAsync();
        var made = await api.PostAsync<ActivityWithFollowUpDto>("/api/v1/activities/with-follow-up", new
        {
            type = ActivityType.Call, direction = ActivityDirection.Outbound, summary = "Called", companyId = acme.Id,
        });
        await api.CreateTaskAsync("Follow up with Acme", null, acme.Id);
        Task<List<Guid>> MarkedAsync() => factory.QueryDbAsync(db => db.Tasks.IgnoreQueryFilters()
            .Where(t => t.AccountId == api.AccountId && t.IsFollowUp).Select(t => t.Id).ToListAsync());
        Assert.Equal([made.FollowUp.Id], await MarkedAsync());

        // As it was before the column existed, then what the migration runs.
        await factory.QueryDbAsync(db => db.Tasks.IgnoreQueryFilters().Where(t => t.AccountId == api.AccountId)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.IsFollowUp, false)));
        await factory.QueryDbAsync(db => db.Database.ExecuteSqlRawAsync(AddTodaySnoozesAndTemplates.Backfill));

        Assert.Equal([made.FollowUp.Id], await MarkedAsync());
    }

    // ---- Speed ----

    [Fact]
    public async Task The_number_of_queries_does_not_grow_with_the_list()
    {
        async Task<int> QueriesAsync(int rows)
        {
            var account = Account.Create("Counting");
            var seed = new List<object> { account };
            for (var i = 0; i < rows; i++)
            {
                var company = Company.Create(account.Id, $"Co {i}");
                var person = Person.Create(account.Id, $"P {i}", company.Id);
                seed.AddRange([company, person, Company.Create(account.Id, $"New {i}"), Deal.Create(account.Id, "Roof", company.Id, person.Id),
                    Activity.Create(account.Id, ActivityType.Call, ActivityDirection.Inbound, Now, "Called", personId: person.Id)]);
            }

            TestDb.Seed([.. seed]);
            var counter = new QueryCounter();
            await using var db = TestDatabase.CreateContext(new TestTenant { AccountId = account.Id }, counter);
            var tenant = new Caller(account.Id);
            var places = new CensusPlaces(DemoMode.Off);
            var repository = new TodayRepository(db, places);
            var handler = new GetTodayQueryHandler(
                tenant, new TodayBuilder(tenant, new AccountRepository(db), repository, new TeamStore(db, tenant), places, factory.Clock), repository, new OneUser(account.Id),
                new CompanyRepository(db, tenant, places), new PersonRepository(db, tenant, places), new ReplyStore(db), factory.Clock);

            var today = (await handler.Handle(new GetTodayQuery(Take: 200), default)).Value;
            Assert.Equal((rows, Math.Min(rows, 5)), (today.Items.Count, today.NewContacts!.Companies.Count));
            return counter.Count;
        }

        var one = await QueriesAsync(1);
        output.WriteLine($"Queries for the page: {one}");
        Assert.InRange(one, 1, 19);
        Assert.Equal(one, await QueriesAsync(60));
    }

    /// <summary>
    /// 1,500 companies, 3,000 people and 5,000 activities right after a bulk load, without PostgreSQL's statistics and then with
    /// them, in a database of its own (<see cref="SpeedLab"/>). The limit is generous for a busy machine; the measured times are
    /// in the test's output.
    /// </summary>
    [Fact]
    public async Task Today_stays_fast_with_1500_companies_and_5000_activities()
    {
        await using var lab = await SpeedLab.CreateAsync();
        lab.Factory.Clock.Set(Now);
        var api = await CrmApi.SignUpAsync(lab.Factory);
        var rows = new List<object>();
        var people = new List<Person>();
        for (var i = 0; i < 1500; i++)
        {
            var company = Company.Create(api.AccountId, $"Company {i:0000}");
            people.AddRange([Person.Create(api.AccountId, $"Ann {i}", company.Id), Person.Create(api.AccountId, $"Bob {i}", company.Id)]);
            rows.Add(company);
            rows.Add(Activity.CreateImportNote(api.AccountId, Now.AddDays(-60), "Imported", company.Id));
            if (i % 5 == 0)
            {
                rows.Add(Deal.Create(api.AccountId, $"Deal {i}", company.Id, null));
                rows.Add(TaskItem.Create(api.AccountId, $"Task {i}", Wednesday.AddDays((i % 7) - 3), company.Id));
            }
        }

        // 3,500 contacts over the first 700 companies.
        for (var i = 0; i < 3500; i++)
        {
            rows.Add(Activity.Create(
                api.AccountId, ActivityType.Call, i % 9 == 0 ? ActivityDirection.Inbound : ActivityDirection.Outbound,
                Now.AddDays(-(i % 60)).AddMinutes(-i), "Called", personId: people[i % 1400].Id));
        }

        rows.AddRange(people);
        await lab.SeedAsync(rows);

        var page = await SpeedLab.TimeAsync(api, Url);
        var count = await SpeedLab.TimeAsync(api, $"{Url}/count");

        var today = await TodayAsync(api);
        output.WriteLine($"Today with {today.Total} items, without statistics: first call {page.First} ms, then median {page.Median} ms, slowest {page.Slowest} ms; count median {count.Median} ms");

        // PostgreSQL collects statistics by itself within a minute or so of a bulk load: the everyday state.
        await lab.AnalyzeAsync();
        var everyday = await SpeedLab.TimeAsync(api, Url);
        output.WriteLine($"Today with statistics: median {everyday.Median} ms, slowest {everyday.Slowest} ms");
        Assert.True(today.Total > 300);
        Assert.Equal((10, 5), (today.Items.Count, today.NewContacts!.Companies.Count));
        Assert.InRange(page.First, 0, 5000);
        Assert.InRange(page.Median, 0, 1000);
        Assert.InRange(everyday.Median, 0, 500);
    }

    private static Task SettingsAsync(CrmApi api, object changes)
    {
        var body = new Dictionary<string, object?>
        {
            ["timeZoneId"] = "America/New_York", ["followUpCadenceDays"] = 7, ["followUpMaxAttempts"] = 3, ["staleDealDays"] = 14,
        };
        foreach (var property in changes.GetType().GetProperties())
        {
            body[property.Name] = property.GetValue(changes);
        }

        return api.SendOkAsync<Application.Features.AccountSettings.AccountSettingsDto>(HttpMethod.Put, "/api/v1/account/settings", body);
    }

    private sealed class Pairs : IEqualityComparer<(string[], string[])>
    {
        public bool Equals((string[], string[]) x, (string[], string[]) y) => x.Item1.SequenceEqual(y.Item1) && x.Item2.SequenceEqual(y.Item2);

        public int GetHashCode((string[], string[]) obj) => 0;
    }

    private sealed record Caller(Guid Account) : ITenantContext
    {
        public Guid? AccountId => Account;

        public Guid? UserId => Account;
    }

    /// <summary>Only the lookup Today makes.</summary>
    private sealed class OneUser(Guid accountId) : IIdentityService
    {
        public Task<AuthUser?> FindByIdAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult<AuthUser?>(new AuthUser(userId, "u@example.com", "Sam B", accountId, UserRoles.Owner));

        public Task<Result<AuthUser>> RegisterAsync(string email, string password, string name, string accountName, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<AuthUser>> CheckCredentialsAsync(string email, string password, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Result<AuthUser>> ChangePasswordAsync(Guid userId, string currentPassword, string newPassword, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> RenameAsync(Guid userId, string name, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> FinishWelcomeAsync(Guid userId, WelcomePart part, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}

using System.Text.Json;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Tasks;
using BragaDesk.Application.Features.Team;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.IntegrationTests.Crm;
using BragaDesk.IntegrationTests.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace BragaDesk.IntegrationTests.Team;

/// <summary>What the team is doing: the cards and "Latest from the team".</summary>
public sealed class TeamWorkTests : IClassFixture<BragaDeskApiFactory>
{
    private const string Url = "/api/v1/team/work";

    // Wednesday, December 16, 10:00 in New York.
    private static readonly DateTime Now = new(2026, 12, 16, 15, 0, 0, DateTimeKind.Utc);
    private readonly BragaDeskApiFactory _factory;

    public TeamWorkTests(BragaDeskApiFactory factory)
    {
        _factory = factory;
        _factory.Clock.Set(Now);
    }

    [Fact]
    public async Task Everybody_sees_what_each_of_them_did_and_has_to_do_and_nobody_else_does()
    {
        var (sam, ana) = await TeamWorld.TeamAsync(_factory);
        var bakery = await sam.Api.CreateCompanyAsync("Moonrise Bakery");
        var odette = await sam.Api.CreatePersonAsync("Odette");
        var deal = await sam.Api.PostAsync<JsonElement>("/api/v1/deals", new { title = "New sign", companyId = bakery.Id });

        await LogAsync(ana, ActivityType.Call, ActivityDirection.Outbound, 5, new { companyId = bakery.Id });
        await LogAsync(ana, ActivityType.Email, ActivityDirection.Outbound, 4, new { personId = odette.Id });
        await LogAsync(ana, ActivityType.LinkedInMessage, ActivityDirection.Outbound, 4, new { personId = odette.Id });
        await LogAsync(ana, ActivityType.Meeting, ActivityDirection.Inbound, 3, new { companyId = bakery.Id });
        await LogAsync(ana, ActivityType.Call, ActivityDirection.Outbound, 2, new { dealId = deal.GetProperty("id").GetGuid() });
        await LogAsync(ana, ActivityType.Email, ActivityDirection.Inbound, 1, new { companyId = bakery.Id }); // the customer did this one
        await LogAsync(sam, ActivityType.Note, ActivityDirection.Internal, 6, new { companyId = bakery.Id });
        await LogAsync(sam, ActivityType.Call, ActivityDirection.Outbound, 24 * 30, new { companyId = bakery.Id });
        foreach (var (title, due) in new[] { ("Late", "2026-12-15"), ("Today", "2026-12-16"), ("Some day", null) })
        {
            await sam.Api.PostAsync<TaskDto>("/api/v1/tasks", new { title, dueOn = due, assignedToUserId = ana.Id });
        }

        var done = await sam.Api.PostAsync<TaskDto>("/api/v1/tasks", new { title = "Done", dueOn = "2026-12-01", assignedToUserId = ana.Id });
        await sam.Api.SendOkAsync<TaskDto>(HttpMethod.Post, $"/api/v1/tasks/{done.Id}/complete");

        // Neither of these is anybody's work: an import, an automatic answer, an email that came back.
        await _factory.QueryDbAsync(async db =>
        {
            db.Add(Activity.CreateImportNote(sam.Api.AccountId, Now.AddMinutes(-5), "Imported", bakery.Id));
            foreach (var direction in new[] { ActivityDirection.Inbound, ActivityDirection.Outbound })
            {
                var notContact = Activity.Create(sam.Api.AccountId, ActivityType.Email, direction, Now.AddMinutes(-5), "x", bakery.Id, byUserId: ana.Id);
                notContact.MarkAsNoContact();
                db.Add(notContact);
            }

            await db.SaveChangesAsync();
            return 0;
        });

        var forSam = await sam.Api.GetAsync<TeamWorkDto>(Url);
        var forAna = await ana.Api.GetAsync<TeamWorkDto>(Url);

        Assert.Equal(TeamWork.Days, forSam.Days);
        Assert.Equal(["Sam", "Ana"], forSam.People.Select(p => p.Name));
        Assert.Equal(["Ana", "Sam"], forAna.People.Select(p => p.Name));
        Assert.Equal([UserRoles.Owner, UserRoles.Member], forSam.People.Select(p => p.Role));
        Assert.Equal(forSam.People.OrderBy(p => p.Id), forAna.People.OrderBy(p => p.Id)); // a member sees the same
        Assert.Equal(forSam.Latest, forAna.Latest);

        var card = forSam.People.Single(p => p.Id == ana.Id);
        Assert.Equal((2, 1, 1, 0, 1), (card.Calls, card.Emails, card.Meetings, card.Notes, card.LinkedInMessages));
        Assert.Equal((3, 1), (card.OpenTasks, card.OverdueTasks));
        Assert.Equal((ActivityType.Call, "Moonrise Bakery", (Guid?)bakery.Id, (Guid?)null, Now.AddHours(-2)), // on the deal: with its company
            (card.Last!.Type, card.Last.With, card.Last.CompanyId, card.Last.PersonId, card.Last.OccurredUtc));
        var mine = forSam.People[0];
        Assert.Equal((0, 0, 0, 1, 0), (mine.Calls, mine.Emails, mine.Meetings, mine.Notes, mine.LinkedInMessages)); // 30 days ago is too long ago
        Assert.Equal(ActivityType.Note, mine.Last!.Type);
        Assert.Equal((0, 2), (mine.Customers, card.Customers)); // Ana reached both first: a company, and a person without one

        // The latest, newest first, with what the customer did, and without the import.
        Assert.Equal(
            [
                (ActivityType.Email, ActivityDirection.Inbound, "Moonrise Bakery"), (ActivityType.Call, ActivityDirection.Outbound, "Moonrise Bakery"),
                (ActivityType.Meeting, ActivityDirection.Inbound, "Moonrise Bakery"),
            ],
            forSam.Latest.Take(3).Select(t => (t.Type, t.Direction, t.With!)));
        Assert.Equal(8, forSam.Latest.Count);
        Assert.Equal("Odette", forSam.Latest.Single(t => t is { Type: ActivityType.LinkedInMessage }).With);

        // Somebody else's account: nothing of it.
        var other = await TeamWorld.SamAsync(_factory, "Other Co");
        var theirs = await other.Api.GetAsync<TeamWorkDto>(Url);
        Assert.Equal(other.Id, Assert.Single(theirs.People).Id);
        Assert.Null(theirs.People[0].Last);
        Assert.Empty(theirs.Latest);
        Assert.Empty((await other.Api.GetAsync<PagedResult<TaskDto>>($"/api/v1/tasks?assignedTo={ana.Id}")).Items);

        // The number on the card and the list it opens are the same tasks.
        var list = await sam.Api.GetAsync<PagedResult<TaskDto>>($"/api/v1/tasks?assignedTo={ana.Id}&done=false");
        Assert.Equal(["Late", "Today", "Some day"], list.Items.Select(t => t.Title));
        Assert.Empty((await sam.Api.GetAsync<PagedResult<TaskDto>>($"/api/v1/tasks?assignedTo={sam.Id}")).Items);
    }

    [Fact]
    public async Task What_was_written_is_not_in_the_answer()
    {
        var (sam, ana) = await TeamWorld.TeamAsync(_factory);
        var bakery = await sam.Api.CreateCompanyAsync("Moonrise Bakery");
        await ana.Api.PostAsync<JsonElement>("/api/v1/activities", new { type = 2, direction = 2, summary = "SecretWordsOfTheReply", companyId = bakery.Id });

        var answer = await (await sam.Api.Http.GetAsync(Url)).Content.ReadAsStringAsync();

        Assert.Contains("Moonrise Bakery", answer);
        Assert.DoesNotContain("SecretWordsOfTheReply", answer);
        Assert.DoesNotContain(ana.Email, answer);
    }

    /// <summary>In New York the day begins at 05:00 UTC in December. The first of the 7 days on Dec 16 is Dec 10.</summary>
    [Fact]
    public async Task The_week_and_overdue_change_at_midnight_in_the_accounts_time_zone()
    {
        var (sam, ana) = await TeamWorld.TeamAsync(_factory);
        var bakery = await sam.Api.CreateCompanyAsync("Moonrise Bakery");
        foreach (var at in new[] { "2026-12-09T05:00:00Z", "2026-12-10T04:59:59Z", "2026-12-10T05:00:00Z" })
        {
            await ana.Api.PostAsync<JsonElement>("/api/v1/activities", new { type = 1, direction = 1, summary = "Called", companyId = bakery.Id, occurredUtc = at });
        }

        await ana.Api.PostAsync<TaskDto>("/api/v1/tasks", new { title = "Send the quote", dueOn = "2026-12-15" });

        Assert.Equal((3, 1, 0), await AtAsync(new DateTime(2026, 12, 16, 4, 59, 59, DateTimeKind.Utc))); // still the 15th there
        Assert.Equal((1, 1, 1), await AtAsync(new DateTime(2026, 12, 16, 5, 0, 0, DateTimeKind.Utc)));
        Assert.Equal((0, 1, 1), await AtAsync(new DateTime(2026, 12, 17, 5, 0, 0, DateTimeKind.Utc)));

        async Task<(int Calls, int Open, int Overdue)> AtAsync(DateTime utc)
        {
            _factory.Clock.Set(utc);
            var card = (await ana.Api.GetAsync<TeamWorkDto>(Url)).People[0];
            return (card.Calls, card.OpenTasks, card.OverdueTasks);
        }
    }

    [Fact]
    public async Task Whoever_left_has_no_card_but_what_they_did_stays_in_the_latest()
    {
        var (sam, ana) = await TeamWorld.TeamAsync(_factory);
        var bakery = await sam.Api.CreateCompanyAsync("Moonrise Bakery");
        await LogAsync(ana, ActivityType.Call, ActivityDirection.Outbound, 1, new { companyId = bakery.Id });
        (await sam.Api.SendAsync(HttpMethod.Post, $"/api/v1/team/members/{ana.Id}/remove", new { giveToUserId = sam.Id })).EnsureSuccessStatusCode();

        var work = await sam.Api.GetAsync<TeamWorkDto>(Url);

        Assert.Equal(sam.Id, Assert.Single(work.People).Id);
        Assert.Equal(ana.Id, Assert.Single(work.Latest).ByUserId);
    }

    [Fact]
    public async Task The_latest_are_ten_and_the_number_of_queries_is_the_same_for_two_people_and_for_eight()
    {
        var (sam, ana) = await TeamWorld.TeamAsync(_factory);
        var bakery = await sam.Api.CreateCompanyAsync("Moonrise Bakery");
        for (var i = 1; i <= 12; i++)
        {
            await LogAsync(i % 2 == 0 ? sam : ana, ActivityType.Call, ActivityDirection.Outbound, i, new { companyId = bakery.Id });
        }

        var two = await QueriesAsync();
        foreach (var name in new[] { "Rosa", "Milo", "Pat", "Ivy", "Lee", "Noa" })
        {
            await LogAsync(await TeamWorld.JoinAsync(_factory, sam, name), ActivityType.Call, ActivityDirection.Outbound, 13, new { companyId = bakery.Id });
        }

        Assert.Equal(two, await QueriesAsync());
        Assert.InRange(two, 1, 10);
        var work = await sam.Api.GetAsync<TeamWorkDto>(Url);
        Assert.Equal(["Sam", "Ana", "Ivy", "Lee", "Milo", "Noa", "Pat", "Rosa"], work.People.Select(p => p.Name));
        Assert.Equal(Enumerable.Range(1, TeamWork.Latest).Select(i => Now.AddHours(-i)), work.Latest.Select(t => t.OccurredUtc));

        async Task<int> QueriesAsync()
        {
            var counter = new QueryCounter();
            using var app = _factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.ConfigureDbContext<AppDbContext>(o => o.AddInterceptors(counter))));
            using var http = app.CreateClient(new() { HandleCookies = false });
            http.DefaultRequestHeaders.Authorization = sam.Api.Http.DefaultRequestHeaders.Authorization;
            (await http.GetAsync(Url)).EnsureSuccessStatusCode();
            var before = counter.Count;
            (await http.GetAsync(Url)).EnsureSuccessStatusCode();
            return counter.Count - before;
        }
    }

    private static Task LogAsync(Member who, ActivityType type, ActivityDirection direction, int hoursAgo, object about)
    {
        var body = new Dictionary<string, object?> { ["type"] = type, ["direction"] = direction, ["summary"] = "x", ["occurredUtc"] = Now.AddHours(-hoursAgo) };
        foreach (var property in about.GetType().GetProperties())
        {
            body[property.Name] = property.GetValue(about);
        }

        return who.Api.PostAsync<JsonElement>("/api/v1/activities", body);
    }
}

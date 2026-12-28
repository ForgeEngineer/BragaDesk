using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.IntegrationTests.Crm;
using BragaDesk.IntegrationTests.Postgres;
using Xunit.Abstractions;

namespace BragaDesk.IntegrationTests.Team;

/// <summary>
/// A team of 25 with 2,000 companies, 4,000 people and 7,000 activities, without PostgreSQL's statistics and with them: every
/// list with the new filters, the Team page, Today both ways, and the question before contacting someone.
/// </summary>
public sealed class TeamSpeedTests(ITestOutputHelper output)
{
    private const int LimitMs = 500;
    private const int TodayLimitMs = 1000;
    private static readonly DateTime Now = new(2026, 12, 16, 15, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Everything_new_stays_fast_with_2000_companies_and_25_users()
    {
        await using var lab = await SpeedLab.CreateAsync();
        lab.Factory.Clock.Set(Now);
        var sam = await TeamWorld.SamAsync(lab.Factory);
        var team = new List<Member> { sam };
        foreach (var name in new[] { "Ana", "Milo", "Pat", "Rosa" }.Concat(Enumerable.Range(6, TeamLimits.MaxPeople - 5).Select(i => $"Teammate {i:00}")))
        {
            team.Add(await TeamWorld.JoinAsync(lab.Factory, sam, name));
        }

        var rows = Rows(sam.Api.AccountId, team.ConvertAll(m => m.Id), out var busiest);
        await lab.SeedAsync(rows);
        string[] lists =
        [
            .. from who in new[] { "me", "nobody", team[1].Id.ToString() }
               from list in new[]
               {
                   "companies?pageSize=100", "companies?pageSize=100&sortBy=bestContact&view=neverContacted", "companies?pageSize=100&view=waitingOnReply",
                   "companies/view-counts?x=1", "companies/tags?x=1", "people?pageSize=100", "people?pageSize=100&page=5", "people/tags?x=1", "deals?pageSize=100", "deals/board?x=1",
               }
               select $"{list}&inCharge={who}",
            "companies?pageSize=100", "people?pageSize=100", "deals/board", "tasks?pageSize=100",
            $"activities?pageSize=100&by={team[1].Id}", $"activities?pageSize=100&page=10&by={team[1].Id}",
            "team/work", "team", $"tasks?pageSize=100&done=false&assignedTo={team[1].Id}",
            $"messages/contact-check?companyId={busiest}",
        ];

        var without = await TimeAsync();
        await lab.AnalyzeAsync();
        var with = await TimeAsync();

        output.WriteLine("Median ms without statistics | with | what");
        foreach (var (url, limit, ms) in without)
        {
            output.WriteLine($"{ms,6} | {with.Single(w => w.Url == url).Ms,6} | {url}");
        }

        Assert.Empty(without.Concat(with).Where(t => t.Ms > t.Limit).Select(t => $"{t.Url}: {t.Ms} ms"));

        async Task<List<(string Url, int Limit, long Ms)>> TimeAsync()
        {
            var times = new List<(string, int, long)>();
            foreach (var url in lists)
            {
                times.Add((url, LimitMs, (await SpeedLab.TimeAsync(sam.Api, $"/api/v1/{url}", times: 5)).Median));
            }

            foreach (var everybody in new[] { true, false })
            {
                (await sam.Api.SendAsync(HttpMethod.Put, "/api/v1/today/view", new { everybody })).EnsureSuccessStatusCode();
                foreach (var url in new[] { "today", "today/count" })
                {
                    times.Add(($"{url}{(everybody ? " (everybody)" : " (mine)")}", TodayLimitMs, (await SpeedLab.TimeAsync(sam.Api, $"/api/v1/{url}", times: 5)).Median));
                }
            }

            return times;
        }
    }

    private static List<object> Rows(Guid accountId, List<Guid> users, out Guid busiest)
    {
        var rows = new List<object>();
        var people = new List<Person>();
        var companies = new List<Company>();
        for (var i = 0; i < 2000; i++)
        {
            var company = Company.Create(accountId, $"Company {i:0000}");
            company.SetTags(i % 2 == 0 ? ["juniper county", "east"] : ["juniper county"]);
            company.PutInCharge(i < 900 ? users[i % users.Count] : null);
            companies.Add(company);
            people.AddRange([Person.Create(accountId, $"Ann {i}", company.Id), Person.Create(accountId, $"Bob {i}", company.Id)]);
            rows.Add(Activity.CreateImportNote(accountId, Now.AddDays(-60), "Imported", company.Id));
            if (i % 5 == 0)
            {
                rows.Add(Deal.Create(accountId, $"Deal {i}", company.Id, null));
                rows.Add(TaskItem.Create(accountId, $"Task {i}", new DateOnly(2026, 12, 13).AddDays(i % 7), company.Id, byUserId: users[i / 5 % users.Count]));
            }
        }

        for (var i = 0; i < 5000; i++)
        {
            rows.Add(Activity.Create(
                accountId, ActivityType.Call, i % 9 == 0 ? ActivityDirection.Inbound : ActivityDirection.Outbound,
                Now.AddDays(-(i % 60)).AddMinutes(-i), "Called", personId: people[i % 1800].Id, byUserId: users[i % users.Count]));
        }

        rows.AddRange(companies);
        rows.AddRange(people);
        busiest = companies[1].Id;
        return rows;
    }
}

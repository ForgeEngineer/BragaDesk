using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.IntegrationTests.Postgres;
using Xunit.Abstractions;

namespace BragaDesk.IntegrationTests.Crm;

/// <summary>
/// The main lists with 2,000 companies, 4,000 people and 5,000 activities, without PostgreSQL's statistics (their state right
/// after a bulk load) and with them. Queries that need statistics to be fast took 0.5 to 3 seconds here.
/// </summary>
public sealed class ListSpeedTests(ITestOutputHelper output)
{
    /// <summary>For the median. These take 5 to 40 ms; the rest is room for a slow, busy machine.</summary>
    private const int LimitMs = 500;

    private static readonly DateTime Now = new(2026, 12, 16, 15, 0, 0, DateTimeKind.Utc);

    private static readonly string[] Cities = ["Raleigh", "Mt Holly", "Gastonia", "Winston Salem", "Nowhere"];

    private static readonly string[] Urls =
    [
        .. from view in new[] { "", "&view=neverContacted", "&view=waitingOnReply", "&view=activeDeal", "&view=customers" }
           from sort in new[] { "name", "createdUtc", "updatedUtc", "bestContact", "nearest" }
           select $"companies?pageSize=100&sortBy={sort}{view}",
        "companies?pageSize=100&page=15",
        "companies?pageSize=100&page=20&sortBy=nearest",
        "companies?withoutPlace=true&sortBy=nearest",
        "companies/view-counts?withoutPlace=true",
        "companies?reachable=true",
        "companies?search=company%201",
        "companies?tag=juniper%20county&tag=east&view=neverContacted&sortBy=bestContact",
        "companies/view-counts",
        "companies/view-counts?reachable=true",
        "companies/tags",
        "companies/tags?view=neverContacted",
        "companies/tags?view=waitingOnReply",
        "people?pageSize=100",
        "people?pageSize=100&page=30",
        "people?pageSize=100&sortBy=createdUtc",
        "people?pageSize=100&sortBy=updatedUtc",
        "people?pageSize=100&sortBy=nearest",
        "people?pageSize=100&page=40&sortBy=nearest",
        "people?withoutPlace=true",
        "people?search=company%20100",
        "people?status=1",
        "people?doNotContact=false",
        "people/tags",
        "deals/board",
        "deals/board?stage=1&page=2",
        "deals?pageSize=100&page=3",
        "activities?pageSize=100",
        "activities?pageSize=100&page=50",
        "activities?imported=false&pageSize=100",
        "tasks?pageSize=100&page=4",
    ];

    [Fact]
    public async Task Lists_stay_fast_without_and_with_statistics()
    {
        await using var lab = await SpeedLab.CreateAsync();
        lab.Factory.Clock.Set(Now);
        var api = await CrmApi.SignUpAsync(lab.Factory);
        await lab.SeedAsync(Rows(api.AccountId));
        await CaptureEndpointsTests.SettingsAsync(api, new { startingPlace = "Charlotte, NC" });

        var without = await TimeAllAsync(api);
        await lab.AnalyzeAsync();
        var with = await TimeAllAsync(api);

        output.WriteLine("Median ms without statistics | with | list");
        foreach (var url in Urls)
        {
            output.WriteLine($"{without[url],6} | {with[url],6} | {url}");
        }

        Assert.Empty(Urls.Where(url => without[url] > LimitMs || with[url] > LimitMs)
            .Select(url => $"{url}: {without[url]} ms without statistics, {with[url]} ms with"));
    }

    private static async Task<Dictionary<string, long>> TimeAllAsync(CrmApi api)
    {
        var medians = new Dictionary<string, long>();
        foreach (var url in Urls)
        {
            medians[url] = (await SpeedLab.TimeAsync(api, $"/api/v1/{url}", times: 5)).Median;
        }

        return medians;
    }

    private static List<object> Rows(Guid accountId)
    {
        var rows = new List<object>();
        var people = new List<Person>();
        for (var i = 0; i < 2000; i++)
        {
            var company = Company.Create(accountId, $"Company {i:0000}", i % 10 == 9 ? RelationshipStatus.Customer : RelationshipStatus.Lead);
            company.UpdateDetails(null, null, null, null, i % 7 == 0 ? null : Cities[i % Cities.Length], "NC", Source.Import);
            company.SetZipCode(i % 5 == 0 ? "27601" : null);
            company.SetTags(i % 2 == 0 ? ["juniper county", "east"] : ["juniper county"]);
            var ann = Person.Create(accountId, $"Ann {i}", company.Id);
            ann.UpdateDetails(ann.Name, null, null, i % 3 == 0 ? null : "704-555-0100", null, Source.Import);
            ann.SetTags(["vip"]);
            ann.MakePrimaryContact();
            people.AddRange([ann, Person.Create(accountId, $"Bob {i}", company.Id)]);
            rows.Add(company);
            rows.Add(Activity.CreateImportNote(accountId, Now.AddDays(-60), "Imported", company.Id));
            if (i % 5 == 0)
            {
                var deal = Deal.Create(accountId, $"Deal {i}", company.Id, null);
                rows.Add(deal);
                rows.Add(TaskItem.Create(accountId, $"Task {i}", new DateOnly(2026, 12, 13).AddDays(i % 7), company.Id));
                if (i % 10 == 0)
                {
                    rows.Add(TaskItem.Create(accountId, $"Deal task {i}", null, null, null, deal.Id));
                }
            }
        }

        // 3,500 contacts with the people of the first 700 companies.
        for (var i = 0; i < 3500; i++)
        {
            rows.Add(Activity.Create(
                accountId, ActivityType.Call, i % 9 == 0 ? ActivityDirection.Inbound : ActivityDirection.Outbound,
                Now.AddDays(-(i % 60)).AddMinutes(-i), "Called", personId: people[i % 1400].Id));
        }

        rows.AddRange(people);
        return rows;
    }
}

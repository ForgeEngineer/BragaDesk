using System.Text.Json;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Demo;
using BragaDesk.Infrastructure.Identity;
using BragaDesk.Infrastructure.Services;

namespace BragaDesk.IntegrationTests.Demo;

/// <summary>The sample business looks busy on every day of the week, also on a Monday, and what happened today is never in the future.</summary>
public sealed class DemoWeekTests(DemoLab lab) : IClassFixture<DemoLab>
{
    /// <summary>What Today showed before the story got the calls and emails of this morning. They must not change it.</summary>
    private static readonly string[] Mine =
    [
        "Moonrise Bakery: Odette Marsh replied today | “Sign over the door” has no next step",
        "Two Wheels Repair: “Order the letters for the van” was due 2 days ago",
        "Harbor Street Cafe: “Call Ida: her quote ends tomorrow” is due today",
        "Paper Fox Books: “Send Leo two ideas for the window” is due today",
        "Willow Street Dental: “Reception sign” was won 2 days ago. Schedule the first step.",
        "Blue Heron Yoga: No reply in 9 days, 1 try so far | “Studio sign” has no next step",
        "Copper Kettle Catering: No reply in 10 days after 3 tries. Try later or let it go?",
        "7 in all",
    ];

    private static readonly string[] Everybody =
    [
        "Moonrise Bakery: Odette Marsh replied today | “Sign over the door” has no next step",
        "Corner Tailor: Emil Novak replied to Ana Torres 2 days ago",
        "Northgate Auto Care: Lena Brandt replied to Ben Walsh 3 days ago",
        "Oakmere Music School: Vera Lund contacted Ben Walsh 9 days ago",
        "Juniper Skin Care: Mara Quinn contacted Ana Torres yesterday",
        "Two Wheels Repair: “Order the letters for the van” was due 2 days ago",
        "Harbor Street Cafe: “Call Ida: her quote ends tomorrow” is due today",
        "Paper Fox Books: “Send Leo two ideas for the window” is due today",
        "Willow Street Dental: “Reception sign” was won 2 days ago. Schedule the first step.",
        "Blue Heron Yoga: No reply in 9 days, 1 try so far | “Studio sign” has no next step",
        "11 in all",
    ];

    [Fact]
    public async Task On_every_weekday_the_week_has_begun_and_Today_is_the_same()
    {
        var app = lab.Start(isDemo: true, ("Demo:LookAroundPerHour", "1000"));
        string[] zones = ["America/New_York", "Pacific/Kiritimati", "Pacific/Pago_Pago"];
        TimeSpan[] times = [TimeSpan.FromSeconds(20), new(7, 5, 0), new(13, 0, 0), new(23, 59, 30)];
        var monday = new DateOnly(2027, 1, 4);
        for (var i = 0; i < 7 * times.Length; i++)
        {
            var (day, time, zone) = (monday.AddDays(i / times.Length), times[i % times.Length], zones[i % zones.Length]);
            var now = AccountCalendar.StartOfDay(day, zone) + time;
            var when = $"{day.DayOfWeek} {time} {zone}";
            app.Clock.Set(now);
            var sam = await Visitor.LookAroundAsync(app, zone);

            var mine = await sam.Api.GetAsync<JsonElement>("/api/v1/today");
            Assert.True(Mine.SequenceEqual(Lines(mine)), $"{when}:\n{string.Join('\n', Lines(mine))}");
            Assert.Equal(0, mine.GetProperty("newContacts").GetProperty("madeToday").GetInt32());
            Assert.DoesNotContain("This week: 0 touches", mine.ToString());
            Assert.Contains("This week: ", mine.ToString());

            (await sam.Api.SendAsync(HttpMethod.Put, "/api/v1/today/view", new { everybody = true })).EnsureSuccessStatusCode();
            var everybody = await sam.Api.GetAsync<JsonElement>("/api/v1/today");
            Assert.True(Everybody.SequenceEqual(Lines(everybody)), $"{when}, everybody:\n{string.Join('\n', Lines(everybody))}");

            await using var db = lab.Open();
            var start = AccountCalendar.StartOfDay(day, zone);
            var names = await db.Users.Where(u => u.AccountId == sam.Api.AccountId).ToDictionaryAsync(u => u.Id, u => u.Name);
            var today = await db.Activities.IgnoreQueryFilters().Where(a => a.AccountId == sam.Api.AccountId && a.OccurredUtc >= start).ToListAsync();
            Assert.All(today, a => Assert.True(a.OccurredUtc <= now, when));
            foreach (var name in new[] { "Sam Rivera", "Ana Torres", "Ben Walsh" })
            {
                var did = today.Where(a => a.Direction == ActivityDirection.Outbound && names[a.ByUserId!.Value] == name).Select(a => a.Type).ToHashSet();
                Assert.True(did.SetEquals([ActivityType.Call, ActivityType.Email]), $"{when}: {name} did {string.Join(", ", did)}");
            }

            // The question about Ana, word for word.
            var paperFox = await db.Companies.IgnoreQueryFilters().SingleAsync(c => c.AccountId == sam.Api.AccountId && c.Name == "Paper Fox Books");
            var check = await sam.Api.GetAsync<JsonElement>($"/api/v1/messages/contact-check?companyId={paperFox.Id}");
            Assert.Contains("\"Ana Torres called Leo yesterday.\"", check.ToString());
        }
    }

    [Theory]
    [InlineData("America/New_York")]
    [InlineData("Pacific/Kiritimati")] // 14 hours ahead
    [InlineData("Pacific/Pago_Pago")] // 11 hours behind
    [InlineData("Asia/Kathmandu")]
    [InlineData("America/Santiago")] // the clocks go forward at midnight
    public void At_every_hour_of_every_weekday_this_morning_is_today_in_its_order_and_over(string zone)
    {
        // A week in January, and those in which the clocks change in New York and in Santiago.
        foreach (var week in new[] { new DateOnly(2027, 1, 4), new DateOnly(2027, 3, 8), new DateOnly(2027, 8, 30), new DateOnly(2027, 11, 1) })
        {
            var from = AccountCalendar.StartOfDay(week, zone);
            for (var now = from; now < from.AddDays(7); now = now.AddMinutes(now.Minute == 0 ? 1 : now.Minute == 1 ? 28 : now.Minute == 29 ? 30 : 1))
            {
                using var db = lab.Open();
                var account = Account.Create("Sample");
                account.UpdateSettings(zone, account.FollowUpCadenceDays, account.FollowUpMaxAttempts, account.StaleDealDays);
                var users = new[] { "me", "ana", "ben" }.ToDictionary(k => k, k => AppUser.Create(account.Id, $"{k}@sample.example", k, now));
                new DemoStory(db, new StarterTemplates(), now, account, users).Write();

                var all = db.ChangeTracker.Entries<Activity>().Select(e => e.Entity).ToList();
                Assert.All(all, a => Assert.True(a.OccurredUtc <= now, $"{now:O}: {a.Summary}"));
                Assert.All(db.WrittenEarlier.Values, w => Assert.True(w.Created <= now && w.Updated <= now, $"{now:O}"));

                var today = AccountCalendar.Today(now, zone);
                var morning = all.Where(a => AccountCalendar.Today(a.OccurredUtc, zone) == today).ToList();
                Assert.True(morning.Count == 7, $"{now:O}: {morning.Count} today"); // six by the team, and the reply
                if (now > AccountCalendar.StartOfDay(today, zone))
                {
                    Assert.Equal(7, morning.Select(a => a.OccurredUtc).Distinct().Count()); // never all in the same moment
                }
            }
        }
    }

    private static List<string> Lines(JsonElement today) =>
        [.. today.GetProperty("items").EnumerateArray().Select(i => $"{i.GetProperty("name").GetString()}: {string.Join(" | ", i.GetProperty("reasons").EnumerateArray().Select(r => r.GetProperty("text").GetString()))}"),
            $"{today.GetProperty("total").GetInt32()} in all"];
}

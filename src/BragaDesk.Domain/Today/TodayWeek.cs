using BragaDesk.Domain.Common;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Domain.Today;

/// <summary>
/// This week, from Monday in the account's time zone until now: how often we contacted someone, how often they contacted us,
/// deals won, and what every open deal is worth today (null when nobody entered a value).
/// </summary>
public sealed record TodayWeek(DateOnly StartsOn, int Touches, int Replies, decimal? OpenValue, int Won)
{
    /// <summary>"This week: 14 touches · 3 replies · $9,200 open · 1 won"</summary>
    public string Text
    {
        get
        {
            string?[] parts =
            [
                TodayText.Count(Touches, "touch", "touches"),
                TodayText.Count(Replies, "reply", "replies"),
                OpenValue is { } open ? $"{TodayText.Money(open)} open" : null,
                $"{Won} won",
            ];
            return "This week: " + string.Join(" · ", parts.Where(p => p is not null));
        }
    }

    public static DateOnly StartOfWeek(DateOnly day) => day.AddDays(-(((int)day.DayOfWeek + 6) % 7));

    public static TodayWeek From(DateOnly today, string timeZoneId, IReadOnlyList<ActivityFact> activities, IReadOnlyList<DealFact> deals)
    {
        var startsOn = StartOfWeek(today);
        var from = AccountCalendar.StartOfDay(startsOn, timeZoneId);
        var to = AccountCalendar.StartOfDay(today.AddDays(1), timeZoneId);
        bool InWeek(DateTime? utc) => utc >= from && utc < to;

        var contacts = activities.Where(a => ContactRules.IsContact(a.Direction, a.IsImported, a.IsNoContact) && InWeek(a.OccurredUtc)).ToList();
        var values = deals.Where(d => d.IsOpen && d.Value is not null).Select(d => d.Value!.Value).ToList();
        return new TodayWeek(
            startsOn,
            contacts.Count(a => a.Direction == ActivityDirection.Outbound),
            contacts.Count(a => a.Direction == ActivityDirection.Inbound),
            values.Count > 0 ? values.Sum() : null,
            deals.Count(d => d.Stage == DealStage.Won && InWeek(d.WonUtc)));
    }
}

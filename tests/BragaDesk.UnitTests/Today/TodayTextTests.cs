using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Today;

namespace BragaDesk.UnitTests.Today;

/// <summary>The line at the top (with the money) and the weekly line.</summary>
public sealed class TodayTextTests
{
    private readonly TodayScenario _s = new();

    private string? Headline(string startWith = "Mike") => TodayText.Headline(_s.Items(), startWith);

    [Fact]
    public void The_headline_counts_the_items_the_money_and_says_where_to_start()
    {
        var acme = _s.Company();
        var mike = _s.Person(company: acme);
        _s.Deal(company: acme, person: mike, value: 9200, expires: TodayScenario.Today);
        _s.Task("Pay the insurance");

        Assert.Equal("2 things need you today · $9,200 is waiting on them. Start with Mike: the quote expires today.", Headline());
    }

    [Fact]
    public void Each_deal_is_counted_once_whatever_it_is_there_for()
    {
        var acme = _s.Company();
        var deal = _s.Deal(company: acme, value: 1000, expires: TodayScenario.Today, changed: 30); // three reasons, with its task
        _s.Task(due: -1, deal: deal);
        _s.Deal("Gutters", acme, value: 250.5m);
        _s.In(1, acme);

        Assert.Equal("1 thing needs you today · $1,250.50 is waiting on it. Start with Mike: they contacted you yesterday.", Headline());
    }

    [Fact]
    public void Without_values_there_is_no_money()
    {
        _s.Deal(company: _s.Company());
        _s.Out(8, _s.Company("B"));
        Assert.Equal("2 things need you today. Start with B: no reply in 8 days.", Headline("B"));

        _s.Deal(company: _s.Company("Zero"), value: 0);
        Assert.DoesNotContain("$", Headline());
    }

    [Fact]
    public void Money_already_won_or_of_someone_not_on_the_list_is_not_waiting()
    {
        _s.Deal(company: _s.Company("Won"), stage: DealStage.Won, won: 1, value: 700);
        var quiet = _s.Deal(company: _s.Company("Quiet"), value: 500);
        _s.Task(due: 5, deal: quiet);

        Assert.Equal("1 thing needs you today. Start with Won: schedule the first step of “Roof”.", Headline("Won"));
    }

    [Fact]
    public void A_task_on_its_own_speaks_for_itself_and_nothing_is_no_line()
    {
        Assert.Null(Headline());
        _s.Task("Renew the license", due: -1);

        Assert.Equal("1 thing needs you today. Start with “Renew the license”: it was due yesterday.", Headline());
    }

    // ---- The week ----

    private TodayWeek Week(DateOnly? today = null, string zone = "America/New_York") =>
        TodayWeek.From(today ?? TodayScenario.Today, zone, _s.Facts.Activities, _s.Facts.Deals);

    [Fact]
    public void The_week_counts_touches_replies_open_money_and_wins()
    {
        var acme = _s.Company();
        _s.Out(0, acme).Out(1, acme).In(2, acme); // Monday
        _s.Out(3, acme); // Sunday: last week
        _s.Log(ActivityDirection.Internal, TodayScenario.Ago(0), acme);
        _s.Deal(company: acme, value: 9000);
        _s.Deal(company: acme, value: 200);
        _s.Deal(company: acme, stage: DealStage.Won, won: 1, value: 50);
        _s.Deal(company: acme, stage: DealStage.Won, won: 3, value: 50);

        Assert.Equal("This week: 2 touches · 1 reply · $9,200 open · 1 won", Week().Text);
    }

    [Fact]
    public void Without_values_the_week_has_no_money()
    {
        _s.Out(0, _s.Company());
        _s.Deal(company: _s.Company());

        Assert.Equal("This week: 1 touch · 0 replies · 0 won", Week().Text);
    }

    [Theory]
    [InlineData("2026-12-14", "2026-12-14")] // Monday
    [InlineData("2026-12-20", "2026-12-14")] // Sunday
    [InlineData("2027-01-01", "2026-12-28")] // across the year
    public void A_week_starts_on_monday(string day, string monday) =>
        Assert.Equal(DateOnly.Parse(monday), TodayWeek.StartOfWeek(DateOnly.Parse(day)));

    [Theory]
    // Monday, December 14 starts at 05:00 UTC in New York.
    [InlineData("2026-12-14T04:59:59Z", "2026-12-14", 0)]
    [InlineData("2026-12-14T05:00:00Z", "2026-12-14", 1)]
    // Sunday, December 20 ends at 05:00 UTC on Monday.
    [InlineData("2026-12-21T04:59:59Z", "2026-12-20", 1)]
    [InlineData("2026-12-21T05:00:00Z", "2026-12-20", 0)]
    // Daylight saving starts on Sunday, March 8, 2026: that week begins at 05:00 UTC and ends at 04:00 UTC.
    [InlineData("2026-03-02T04:59:59Z", "2026-03-08", 0)]
    [InlineData("2026-03-02T05:00:00Z", "2026-03-08", 1)]
    [InlineData("2026-03-09T03:59:59Z", "2026-03-08", 1)]
    [InlineData("2026-03-09T04:00:00Z", "2026-03-08", 0)]
    // It ends on Sunday, November 1, 2026: begins at 04:00 UTC and ends at 05:00 UTC.
    [InlineData("2026-10-26T03:59:59Z", "2026-11-01", 0)]
    [InlineData("2026-10-26T04:00:00Z", "2026-11-01", 1)]
    [InlineData("2026-11-02T04:59:59Z", "2026-11-01", 1)]
    [InlineData("2026-11-02T05:00:00Z", "2026-11-01", 0)]
    public void The_week_changes_at_midnight_of_the_accounts_zone(string at, string today, int touches)
    {
        _s.Log(ActivityDirection.Outbound, TodayScenario.Utc(at), _s.Company());

        Assert.Equal(touches, Week(DateOnly.Parse(today)).Touches);
    }

    [Theory]
    [InlineData("0", "$0")]
    [InlineData("1234567", "$1,234,567")]
    [InlineData("99.9", "$99.90")]
    [InlineData("100.00", "$100")]
    public void Money_has_cents_only_when_there_are_some(string value, string text) =>
        Assert.Equal(text, TodayText.Money(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture)));
}

using System.Globalization;
using BragaDesk.Domain.Capture;
using BragaDesk.Domain.Common;

namespace BragaDesk.UnitTests.Capture;

public sealed class DateWordsTests
{
    private const string NewYork = "America/New_York";

    // Wednesday, December 23, 2026.
    private static readonly DateOnly Wednesday = new(2026, 12, 23);

    [Theory]
    [InlineData("today", "2026-12-23")]
    [InlineData("by end of day", "2026-12-23")]
    [InlineData("EOD", "2026-12-23")]
    [InlineData("this afternoon", "2026-12-23")]
    [InlineData("tonight", "2026-12-23")]
    [InlineData("tomorrow", "2026-12-24")]
    [InlineData("tomorow", "2026-12-24")]
    [InlineData("first thing tomorrow morning", "2026-12-24")]
    [InlineData("tomorrow at 3pm", "2026-12-24")]
    [InlineData("tomorrow at 10:30 a.m.", "2026-12-24")]
    [InlineData("the day after tomorrow", "2026-12-25")]
    [InlineData("by Friday", "2026-12-25")]
    [InlineData("until Friday", "2026-12-25")]
    [InlineData("valid through January 31", "2027-01-31")]
    [InlineData("on Fri.", "2026-12-25")]
    [InlineData("this Friday", "2026-12-25")]
    [InlineData("by end of day Friday", "2026-12-25")]
    [InlineData("no later than Friday at noon", "2026-12-25")]
    [InlineData("coming Wednesday", "2026-12-30")]
    [InlineData("Monday", "2026-12-28")]
    [InlineData("next Monday", "2026-12-28")]
    [InlineData("next Friday", "2027-01-01")]
    [InlineData("Friday next week", "2027-01-01")]
    [InlineData("next week", "2026-12-28")]
    [InlineData("early next week", "2026-12-28")]
    [InlineData("the end of the week", "2026-12-25")]
    [InlineData("end of next week", "2027-01-01")]
    [InlineData("end of the month", "2026-12-31")]
    [InlineData("end of next month", "2027-01-31")]
    [InlineData("next month", "2027-01-01")]
    [InlineData("in 3 days", "2026-12-26")]
    [InlineData("in three days", "2026-12-26")]
    [InlineData("within a week", "2026-12-30")]
    [InlineData("in a couple of weeks", "2027-01-06")]
    [InlineData("two weeks from now", "2027-01-06")]
    [InlineData("a week from Friday", "2027-01-01")]
    [InlineData("in 2 business days", "2026-12-25")]
    [InlineData("in 3 business days", "2026-12-28")]
    [InlineData("in a month", "2027-01-23")]
    [InlineData("the 28th", "2026-12-28")]
    [InlineData("the 5th", "2027-01-05")]
    [InlineData("the 15th of next month", "2027-01-15")]
    [InlineData("January 5", "2027-01-05")]
    [InlineData("Jan. 5th", "2027-01-05")]
    [InlineData("5 January", "2027-01-05")]
    [InlineData("the 5th of January", "2027-01-05")]
    [InlineData("March 3, 2027", "2027-03-03")]
    [InlineData("1/5", "2027-01-05")]
    [InlineData("1/5/27", "2027-01-05")]
    [InlineData("2027-01-05", "2027-01-05")]
    [InlineData("Tuesday, January 5", "2027-01-05")]
    [InlineData("Monday the 28th", "2026-12-28")]
    public void Due_dates(string words, string expected) => Assert.Equal(Day(expected), DateWords.Resolve(words, Wednesday, DateDirection.Future));

    [Theory]
    [InlineData("today", "2026-12-23")]
    [InlineData("just now", "2026-12-23")]
    [InlineData("this morning", "2026-12-23")]
    [InlineData("yesterday", "2026-12-22")]
    [InlineData("yesterday afternoon", "2026-12-22")]
    [InlineData("last night", "2026-12-22")]
    [InlineData("the day before yesterday", "2026-12-21")]
    [InlineData("Monday", "2026-12-21")]
    [InlineData("on Friday", "2026-12-18")]
    [InlineData("last Friday", "2026-12-18")]
    [InlineData("last Wednesday", "2026-12-16")]
    [InlineData("Tuesday last week", "2026-12-15")]
    [InlineData("3 days ago", "2026-12-20")]
    [InlineData("a week ago", "2026-12-16")]
    [InlineData("a couple of days ago", "2026-12-21")]
    [InlineData("the 20th", "2026-12-20")]
    [InlineData("the 28th", "2026-11-28")]
    [InlineData("12/20", "2026-12-20")]
    [InlineData("December 1st", "2026-12-01")]
    [InlineData("March 3, 2025", "2025-03-03")]
    public void Days_that_passed(string words, string expected) => Assert.Equal(Day(expected), DateWords.Resolve(words, Wednesday, DateDirection.Past));

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("soon")]
    [InlineData("asap")]
    [InlineData("in a few days")]
    [InlineData("3 days")]
    [InlineData("Wednesday")]          // today or in a week?
    [InlineData("Friday or Monday")]
    [InlineData("before Friday")]
    [InlineData("this weekend")]
    [InlineData("in the spring")]
    [InlineData("at 3pm")]
    [InlineData("yesterday")]          // not a due date
    [InlineData("the 32nd")]
    [InlineData("February 30")]
    [InlineData("February 29")]        // 2026 has none
    [InlineData("13/5")]
    [InlineData("November 20")]        // a month ago: a slip, not next year
    [InlineData("Friday the 28th")]    // the 28th is a Monday
    public void Vague_or_impossible_due_dates_are_asked_about(string? words) => Assert.Null(DateWords.Resolve(words, Wednesday, DateDirection.Future));

    [Theory]
    [InlineData("tomorrow")]
    [InlineData("next week")]
    [InlineData("January 5, 2027")]
    [InlineData("in 3 days")]
    [InlineData("Wednesday")]
    public void Nothing_that_happened_is_in_the_future(string words) => Assert.Null(DateWords.Resolve(words, Wednesday, DateDirection.Past));

    [Theory]
    [InlineData("2027-01-31", "in a month", "2027-02-28")]
    [InlineData("2027-01-31", "tomorrow", "2027-02-01")]
    [InlineData("2027-01-31", "end of the month", "2027-01-31")]
    [InlineData("2028-02-28", "tomorrow", "2028-02-29")]
    [InlineData("2028-02-01", "end of the month", "2028-02-29")]
    [InlineData("2027-04-30", "the 1st", "2027-05-01")]
    [InlineData("2027-04-30", "the 30th", "2027-04-30")]
    [InlineData("2027-04-10", "the 31st", null)]            // April has 30 days: which month is meant?
    [InlineData("2026-12-31", "tomorrow", "2027-01-01")]
    [InlineData("2026-12-27", "next Friday", "2027-01-01")] // a Sunday
    [InlineData("2026-12-26", "end of the week", null)]     // a Saturday
    [InlineData("2026-12-25", "by Friday", null)]           // a Friday
    [InlineData("2026-12-25", "next Friday", "2027-01-01")]
    public void Around_the_end_of_a_month_a_year_and_a_week(string today, string words, string? expected) =>
        Assert.Equal(expected is null ? null : Day(expected), DateWords.Resolve(words, Day(today), DateDirection.Future));

    // "Tomorrow" is the account's tomorrow, whatever day it is in UTC, also on the nights the clocks change.
    [Theory]
    [InlineData("2026-12-24T04:59:59Z", "2026-12-24")] // 23:59:59 on the 23rd in New York
    [InlineData("2026-12-24T05:00:00Z", "2026-12-25")] // midnight
    [InlineData("2027-01-01T04:30:00Z", "2027-01-01")] // still December 31
    [InlineData("2027-03-14T04:59:59Z", "2027-03-14")] // the night before the clocks go forward
    [InlineData("2027-03-14T05:00:00Z", "2027-03-15")]
    [InlineData("2027-03-15T03:59:59Z", "2027-03-15")] // the day has 23 hours: midnight is now 04:00 UTC
    [InlineData("2027-03-15T04:00:00Z", "2027-03-16")]
    [InlineData("2026-11-01T04:00:00Z", "2026-11-02")] // the clocks go back this day
    [InlineData("2026-11-02T04:59:59Z", "2026-11-02")]
    [InlineData("2026-11-02T05:00:00Z", "2026-11-03")]
    public void Tomorrow_follows_the_accounts_midnight(string utcNow, string expected)
    {
        var now = DateTime.Parse(utcNow, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal);
        Assert.Equal(Day(expected), DateWords.Resolve("tomorrow", AccountCalendar.Today(now, NewYork), DateDirection.Future));
    }

    [Theory]
    [InlineData("2027-03-14")]
    [InlineData("2026-11-01")]
    [InlineData("2026-12-20")]
    public void Something_logged_for_an_earlier_day_falls_on_that_day(string date)
    {
        var now = new DateTime(2027, 6, 1, 15, 0, 0, DateTimeKind.Utc);
        var moment = AccountCalendar.Moment(Day(date), now, NewYork);
        Assert.Equal(Day(date), AccountCalendar.Today(moment, NewYork));
        Assert.Equal(now, AccountCalendar.Moment(new DateOnly(2027, 6, 1), now, NewYork));
    }

    private static DateOnly Day(string date) => DateOnly.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture);
}

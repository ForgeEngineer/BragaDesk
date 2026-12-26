using BragaDesk.Application.Common.Time;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;

namespace BragaDesk.UnitTests.Domain;

/// <summary>"Today" is the account's local date, with fixed instants around midnight and DST changes.</summary>
public sealed class AccountCalendarTests
{
    [Theory]
    // New York, winter (EST, UTC-5)
    [InlineData("2026-01-15T04:59:59Z", "America/New_York", "2026-01-14")]
    [InlineData("2026-01-15T05:00:00Z", "America/New_York", "2026-01-15")]
    // New York, summer (EDT, UTC-4)
    [InlineData("2026-07-01T03:59:59Z", "America/New_York", "2026-06-30")]
    [InlineData("2026-07-01T04:00:00Z", "America/New_York", "2026-07-01")]
    // The night DST starts (Mar 8, 2026, 2:00 local): midnight was still EST.
    [InlineData("2026-03-08T04:59:00Z", "America/New_York", "2026-03-07")]
    [InlineData("2026-03-08T05:00:00Z", "America/New_York", "2026-03-08")]
    // Ahead of UTC: Tokyo is already tomorrow.
    [InlineData("2026-12-21T15:00:00Z", "Asia/Tokyo", "2026-12-22")]
    [InlineData("2026-12-21T14:59:59Z", "Asia/Tokyo", "2026-12-21")]
    // UTC itself.
    [InlineData("2026-12-31T23:59:59Z", "Etc/UTC", "2026-12-31")]
    public void Today_is_the_local_calendar_date(string utc, string zone, string expected)
    {
        var instant = DateTime.Parse(utc, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal);

        Assert.Equal(DateOnly.Parse(expected), AccountCalendar.Today(instant, zone));
    }

    [Fact]
    public void Unspecified_kind_is_taken_as_utc()
    {
        var unspecified = new DateTime(2026, 1, 15, 4, 0, 0, DateTimeKind.Unspecified);

        Assert.Equal(new DateOnly(2026, 1, 14), AccountCalendar.Today(unspecified, "America/New_York"));
    }

    [Fact]
    public void Unknown_zone_throws()
    {
        Assert.ThrowsAny<TimeZoneNotFoundException>(() => AccountCalendar.Today(DateTime.UtcNow, "Not/AZone"));
    }

    [Fact]
    public void Clock_extension_uses_the_clocks_now()
    {
        IClock clock = new FixedClock(new DateTime(2026, 3, 10, 3, 30, 0, DateTimeKind.Utc));

        Assert.Equal(new DateOnly(2026, 3, 9), clock.TodayIn("America/New_York"));
        Assert.Equal(new DateOnly(2026, 3, 10), clock.TodayIn("Europe/London"));
    }

    [Fact]
    public void Utc_instant_converts_offsets_and_keeps_utc()
    {
        var utc = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
        var local = utc.ToLocalTime();

        Assert.Equal(utc, UtcInstant.From(utc));
        Assert.Equal(utc, UtcInstant.From(local));
        Assert.Equal(DateTimeKind.Utc, UtcInstant.From(new DateTime(2026, 12, 1, 12, 0, 0)).Kind);
        Assert.Null(UtcInstant.From((DateTime?)null));
    }

    [Theory]
    [InlineData("America/New_York", true)]
    [InlineData("Asia/Tokyo", true)]
    [InlineData(" Europe/London ", true)]
    [InlineData("Eastern Standard Time", false)]
    [InlineData("Not/AZone", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_iana_zone_ids_are_known(string? zone, bool known)
    {
        Assert.Equal(known, global::BragaDesk.Domain.Entities.Account.IsKnownTimeZoneId(zone));
    }

    private sealed class FixedClock(DateTime utcNow) : IClock
    {
        public DateTime UtcNow => utcNow;
    }
}

using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;

namespace BragaDesk.Application.Common.Time;

public static class ClockExtensions
{
    /// <summary>Today's date in the account's calendar (<paramref name="timeZoneId"/> is the account's IANA zone).</summary>
    public static DateOnly TodayIn(this IClock clock, string timeZoneId) =>
        AccountCalendar.Today(clock.UtcNow, timeZoneId);
}

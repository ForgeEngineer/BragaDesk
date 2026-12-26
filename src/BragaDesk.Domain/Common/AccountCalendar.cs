namespace BragaDesk.Domain.Common;

/// <summary>
/// Turns an instant into the account's calendar. "Today", due dates and "overdue" are always the account's local
/// date (its IANA <c>TimeZoneId</c>), never the server's or UTC's.
/// </summary>
public static class AccountCalendar
{
    /// <summary>The calendar date in <paramref name="timeZoneId"/> at the UTC instant <paramref name="utcNow"/>.</summary>
    public static DateOnly Today(DateTime utcNow, string timeZoneId)
    {
        var utc = utcNow.Kind switch
        {
            DateTimeKind.Utc => utcNow,
            DateTimeKind.Local => utcNow.ToUniversalTime(),
            _ => DateTime.SpecifyKind(utcNow, DateTimeKind.Utc),
        };

        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utc, zone));
    }

    /// <summary>
    /// When something that happened on <paramref name="date"/> is logged: now when that is today, else noon of that day (a
    /// time that exists on every day, also when the clocks change).
    /// </summary>
    public static DateTime Moment(DateOnly date, DateTime utcNow, string timeZoneId) =>
        date == Today(utcNow, timeZoneId) ? utcNow : StartOfDay(date, timeZoneId) is var start && Today(start.AddHours(12), timeZoneId) == date
            ? start.AddHours(12)
            : start;

    /// <summary>The UTC instant at which <paramref name="date"/> begins in <paramref name="timeZoneId"/>.</summary>
    public static DateTime StartOfDay(DateOnly date, string timeZoneId)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(timeZoneId);
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified);

        // Where the clocks go forward at midnight, the day begins at the first time that exists.
        while (zone.IsInvalidTime(local))
        {
            local = local.AddMinutes(15);
        }

        // Where they go back over midnight, 00:00 happens twice: the day begins at the first (the larger offset).
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        var ticks = Math.Clamp(local.Ticks - offset.Ticks, DateTime.MinValue.Ticks, DateTime.MaxValue.Ticks);
        return new DateTime(ticks, DateTimeKind.Utc);
    }
}

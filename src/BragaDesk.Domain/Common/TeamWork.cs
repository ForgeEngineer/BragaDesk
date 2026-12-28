namespace BragaDesk.Domain.Common;

/// <summary>
/// What the Team page shows of everybody's work. It is there so that nobody does the same thing twice, not to watch or compare
/// people: no ranking, no score, no percentage, and never when somebody was last here.
/// </summary>
public static class TeamWork
{
    /// <summary>Days of the account's calendar, today included.</summary>
    public const int Days = 7;

    /// <summary>"Latest from the team".</summary>
    public const int Latest = 10;

    /// <summary>The first moment that counts: the beginning of the first of those days, in the account's time zone.</summary>
    public static DateTime Since(DateOnly today, string timeZoneId) => AccountCalendar.StartOfDay(today.AddDays(1 - Days), timeZoneId);
}

using System.Globalization;
using System.Text.RegularExpressions;
using BragaDesk.Domain.Common;

namespace BragaDesk.Domain.Messages;

/// <summary>The one or two sentences the user noticed about a company. Pure: the time is passed in.</summary>
public static partial class ObservationRules
{
    public const int MaxLength = 500;

    /// <summary>Older than this, it is asked whether it is still true.</summary>
    public const int OldAfterDays = 60;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>On one line, so that it reads the same in a subject and in a message. Null when blank.</summary>
    public static string? Normalize(string? text) => string.IsNullOrWhiteSpace(text) ? null : Spaces().Replace(text.Trim(), " ");

    /// <summary>Whether this message says it.</summary>
    public static bool IsIn(string? observation, string? subject, string? body) =>
        !string.IsNullOrEmpty(observation)
        && (subject?.Contains(observation, StringComparison.Ordinal) == true || body?.Contains(observation, StringComparison.Ordinal) == true);

    /// <summary>More than <see cref="OldAfterDays"/> days ago, counted in the account's calendar.</summary>
    public static bool IsOld(DateTime writtenUtc, DateTime utcNow, string timeZoneId) =>
        AccountCalendar.Today(utcNow, timeZoneId).DayNumber - AccountCalendar.Today(writtenUtc, timeZoneId).DayNumber > OldAfterDays;

    public static string UsedNote(DateTime usedUtc, string? with, DateTime utcNow, string timeZoneId) =>
        $"You used this on {Day(usedUtc, utcNow, timeZoneId)}{(with is null ? string.Empty : $" with {with}")}.";

    public static string OldNote(DateTime writtenUtc, DateTime utcNow, string timeZoneId) => $"You wrote this on {Day(writtenUtc, utcNow, timeZoneId)}.";

    /// <summary>"Dec 28", with the year when it is not this one.</summary>
    private static string Day(DateTime utc, DateTime utcNow, string timeZoneId)
    {
        var day = AccountCalendar.Today(utc, timeZoneId);
        return day.ToString(day.Year == AccountCalendar.Today(utcNow, timeZoneId).Year ? "MMM d" : "MMM d, yyyy", CultureInfo.InvariantCulture);
    }
}

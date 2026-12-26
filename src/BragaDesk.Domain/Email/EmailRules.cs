using System.Text.RegularExpressions;
using BragaDesk.Domain.Common;

namespace BragaDesk.Domain.Email;

/// <summary>The rules of sending one email to one person. Pure: the time and the facts are passed in.</summary>
public static partial class EmailRules
{
    /// <summary>Asked about before writing to the same person again.</summary>
    public const int RecentDays = 3;

    [GeneratedRegex(@"\{[^{}]*\}")]
    private static partial Regex Placeholder();

    /// <summary>The first thing in braces, or null. Nothing in braces was ever meant for a customer.</summary>
    public static string? UnfilledPlaceholder(string? text) =>
        text is not null && Placeholder().Match(text) is { Success: true } found ? found.Value : null;

    /// <summary>The address and the opt-out sentence stay until this person has replied: from then on it is a conversation.</summary>
    public static bool IsFooterRequired(bool hasReplied) => !hasReplied;

    /// <summary>"yesterday", when the last email to them was at most <see cref="RecentDays"/> days of the account's calendar ago; else null.</summary>
    public static string? RecentlyEmailed(DateTime? lastUtc, DateTime utcNow, string timeZoneId)
    {
        if (lastUtc is not { } last)
        {
            return null;
        }

        var days = AccountCalendar.Today(utcNow, timeZoneId).DayNumber - AccountCalendar.Today(last, timeZoneId).DayNumber;
        return days switch
        {
            <= 0 => "today",
            1 => "yesterday",
            <= RecentDays => $"{days} days ago",
            _ => null,
        };
    }

    /// <summary>From this instant an email counts toward today's limit: the account's midnight.</summary>
    public static DateTime LimitCountsFrom(DateTime utcNow, string timeZoneId) =>
        AccountCalendar.StartOfDay(AccountCalendar.Today(utcNow, timeZoneId), timeZoneId);
}

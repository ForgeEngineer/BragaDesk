using System.Globalization;
using System.Text.RegularExpressions;

namespace BragaDesk.Domain.Capture;

/// <summary>Which way a day without a year or a date points: a due date is ahead, something that happened is behind.</summary>
public enum DateDirection
{
    Future = 1,
    Past = 2,
}

/// <summary>
/// Turns the words someone used for a day ("by Friday", "the 15th", "in two weeks") into a date of the account's calendar.
/// Anything vague or readable in two ways gives null, and the person is asked: a wrong date is worse than an empty one.
/// Weeks start on Monday. Pure: "today" is passed in, already in the account's time zone.
/// </summary>
public static partial class DateWords
{
    /// <summary>A day without a year that passed (or is ahead) by less than this is more likely a slip than next year.</summary>
    private const int LikelySlipDays = 90;

    private static readonly Dictionary<string, DayOfWeek> Weekdays = new()
    {
        ["monday"] = DayOfWeek.Monday, ["mon"] = DayOfWeek.Monday,
        ["tuesday"] = DayOfWeek.Tuesday, ["tue"] = DayOfWeek.Tuesday, ["tues"] = DayOfWeek.Tuesday,
        ["wednesday"] = DayOfWeek.Wednesday, ["wed"] = DayOfWeek.Wednesday, ["weds"] = DayOfWeek.Wednesday,
        ["thursday"] = DayOfWeek.Thursday, ["thu"] = DayOfWeek.Thursday, ["thur"] = DayOfWeek.Thursday, ["thurs"] = DayOfWeek.Thursday,
        ["friday"] = DayOfWeek.Friday, ["fri"] = DayOfWeek.Friday,
        ["saturday"] = DayOfWeek.Saturday, ["sat"] = DayOfWeek.Saturday,
        ["sunday"] = DayOfWeek.Sunday, ["sun"] = DayOfWeek.Sunday,
    };

    private static readonly string[] MonthNames =
        ["january", "february", "march", "april", "may", "june", "july", "august", "september", "october", "november", "december"];

    private static readonly Dictionary<string, int> Numbers = new()
    {
        ["a"] = 1, ["an"] = 1, ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7,
        ["eight"] = 8, ["nine"] = 9, ["ten"] = 10, ["eleven"] = 11, ["twelve"] = 12, ["a couple of"] = 2, ["a couple"] = 2,
        ["couple of"] = 2, ["couple"] = 2,
    };

    private const string Day = @"(?<day>\d{1,2})(?:st|nd|rd|th)?";
    private const string Month = @"(?<month>jan(?:uary)?|feb(?:ruary)?|mar(?:ch)?|apr(?:il)?|may|june?|july?|aug(?:ust)?|sept?(?:ember)?|oct(?:ober)?|nov(?:ember)?|dec(?:ember)?)";
    private const string Count = @"(?<n>\d{1,3}|a couple of|a couple|couple of|couple|an?|one|two|three|four|five|six|seven|eight|nine|ten|eleven|twelve)";
    private const string Unit = @"(?<unit>business day|working day|day|week|month)s?";

    [GeneratedRegex(@"\b(?:end of (?:the )?(?:business )?day|close of business|eod|eob|cob)\b")]
    private static partial Regex EndOfDay();

    [GeneratedRegex(@"\s*\b(?:at )?(?:\d{1,2}(?::\d{2})? ?(?:am|pm)|\d{1,2}:\d{2}|noon|midday)$|\s*\bat \d{1,2}$|\s*\b(?:in the )?(?:morning|afternoon|evening|night)$|\s*\bat the latest$")]
    private static partial Regex Tail();

    [GeneratedRegex(@"^(?:by|until|till|through|valid|good|on|due|for|no later than|not later than|sometime|some time|first thing|early|at)\b\s*")]
    private static partial Regex Lead();

    [GeneratedRegex(@"^(?:in |within )?" + Count + " " + Unit + @"(?<way> ago| from (?<from>.+))?$")]
    private static partial Regex Span();

    [GeneratedRegex("^" + Month + " " + Day + @"(?: (?<year>\d{4}))?$")]
    private static partial Regex MonthDay();

    [GeneratedRegex("^(?:the )?" + Day + "(?: of)? " + Month + @"(?: (?<year>\d{4}))?$")]
    private static partial Regex DayMonth();

    [GeneratedRegex(@"^(?<m>\d{1,2})/(?<day>\d{1,2})(?:/(?<year>\d{4}|\d{2}))?$")]
    private static partial Regex Slashes();

    [GeneratedRegex(@"^(?<year>\d{4})-(?<m>\d{2})-(?<day>\d{2})$")]
    private static partial Regex Iso();

    [GeneratedRegex(@"^(?:the )?(?<day>\d{1,2})(?:st|nd|rd|th)(?:(?: of)? (?<which>this|next) month)?$")]
    private static partial Regex DayOnly();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    public static DateOnly? Resolve(string? words, DateOnly today, DateDirection direction)
    {
        if (string.IsNullOrWhiteSpace(words) || words.Length > 100)
        {
            return null;
        }

        var text = words.ToLowerInvariant().Replace("’", string.Empty).Replace("'", string.Empty).Replace("a.m.", "am").Replace("p.m.", "pm");
        text = Clean(text.Replace(',', ' ').Replace('.', ' ').Replace('!', ' ').Replace('(', ' ').Replace(')', ' '));

        var withoutEnd = Clean(EndOfDay().Replace(text, " "));
        var endOfDay = withoutEnd != text;
        text = withoutEnd;

        for (var before = string.Empty; before != text;)
        {
            before = text;
            text = Clean(Lead().Replace(text, string.Empty));
        }

        // "this morning" is today; the time itself is not kept, because tasks have dates only.
        if (text is "this morning" or "this afternoon" or "this evening" or "tonight" || (endOfDay && text is "" or "by"))
        {
            return today;
        }

        if (text is "last night" or "yesterday night")
        {
            return direction == DateDirection.Past ? today.AddDays(-1) : null;
        }

        for (var before = string.Empty; before != text;)
        {
            before = text;
            text = Clean(Tail().Replace(text, string.Empty));
        }

        return ResolveDay(text, today, direction) is { } day && Fits(day, today, direction, text) ? day : null;
    }

    private static string Clean(string text) => Spaces().Replace(text, " ").Trim();

    // Something that happened is never in the future, and a due date never in the past, unless its year was written.
    private static bool Fits(DateOnly day, DateOnly today, DateDirection direction, string text) =>
        direction == DateDirection.Past ? day <= today : day >= today || Iso().IsMatch(text) || HasYear(text);

    private static bool HasYear(string text) =>
        MonthDay().Match(text).Groups["year"].Success || DayMonth().Match(text).Groups["year"].Success || Slashes().Match(text).Groups["year"].Success;

    private static DateOnly? ResolveDay(string text, DateOnly today, DateDirection direction)
    {
        var monday = today.AddDays(-DaysSinceMonday(today.DayOfWeek));
        switch (text)
        {
            case "today" or "earlier today" or "earlier" or "now" or "just now": return today;
            case "tomorrow" or "tmrw" or "tmr" or "tomorow" or "tommorow" or "tommorrow": return today.AddDays(1);
            case "day after tomorrow" or "the day after tomorrow": return today.AddDays(2);
            case "yesterday": return today.AddDays(-1);
            case "day before yesterday" or "the day before yesterday": return today.AddDays(-2);
            case "next week" or "the beginning of next week" or "beginning of next week": return monday.AddDays(7);
            case "next month": return FirstOfMonth(today).AddMonths(1);
            case "end of week" or "end of the week" or "the end of the week" or "end of this week":
                return today <= monday.AddDays(4) ? monday.AddDays(4) : null; // said on a weekend: which week?
            case "end of next week" or "the end of next week": return monday.AddDays(11);
            case "end of month" or "end of the month" or "the end of the month" or "end of this month":
                return FirstOfMonth(today).AddMonths(1).AddDays(-1);
            case "end of next month" or "the end of next month": return FirstOfMonth(today).AddMonths(2).AddDays(-1);
        }

        return Weekday(text, today, monday, direction) ?? InDays(text, today, direction) ?? Calendar(text, today, direction);
    }

    private static DateOnly? Weekday(string text, DateOnly today, DateOnly monday, DateDirection direction)
    {
        var parts = text.Split(' ');
        var found = Array.FindIndex(parts, Weekdays.ContainsKey);
        if (found < 0)
        {
            return null;
        }

        var day = Weekdays[parts[found]];
        var rest = string.Join(' ', parts.Where((_, i) => i != found));
        var ahead = ((int)day - (int)today.DayOfWeek + 7) % 7;
        switch (rest)
        {
            // Said on the same weekday, "Friday" may be today or a week away: ask.
            case "" or "this" when ahead == 0: return null;
            case "" or "this" when direction == DateDirection.Future: return today.AddDays(ahead);
            case "" or "last" or "past" or "this past" when direction == DateDirection.Past: return today.AddDays(ahead == 0 ? -7 : ahead - 7);
            case "this" when direction == DateDirection.Past: return monday.AddDays(DaysSinceMonday(day));
            case "coming" or "this coming": return today.AddDays(ahead == 0 ? 7 : ahead);
            case "next" or "next week" or "next week on" or "of next week": return monday.AddDays(7 + DaysSinceMonday(day));
            case "last week" or "of last week": return monday.AddDays(DaysSinceMonday(day) - 7);
            case "this week" or "of this week": return monday.AddDays(DaysSinceMonday(day));
        }

        // "Friday the 15th", "Friday, March 15": only when the two agree.
        return Calendar(rest, today, direction) is { } date && date.DayOfWeek == day ? date : null;
    }

    private static DateOnly? InDays(string text, DateOnly today, DateDirection direction)
    {
        var match = Span().Match(text);
        if (!match.Success)
        {
            return null;
        }

        var said = match.Groups["n"].Value;
        var count = Numbers.TryGetValue(said, out var n) ? n : int.Parse(said, CultureInfo.InvariantCulture);
        var way = match.Groups["way"].Value;
        var start = today;
        if (match.Groups["from"].Success && match.Groups["from"].Value is not ("now" or "today"))
        {
            if (ResolveDay(match.Groups["from"].Value, today, direction) is not { } from)
            {
                return null;
            }

            start = from;
        }

        // "3 days" alone says nothing about when: it needs "in", "within", "ago" or "from".
        if (way.Length == 0 && !text.StartsWith("in ", StringComparison.Ordinal) && !text.StartsWith("within ", StringComparison.Ordinal))
        {
            return null;
        }

        var sign = way == " ago" ? -1 : 1;
        return match.Groups["unit"].Value switch
        {
            "day" => start.AddDays(sign * count),
            "week" => start.AddDays(sign * count * 7),
            "month" => start.AddMonths(sign * count),
            _ => BusinessDays(start, sign, count),
        };
    }

    private static DateOnly BusinessDays(DateOnly day, int sign, int count)
    {
        for (var left = count; left > 0;)
        {
            day = day.AddDays(sign);
            left -= day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday ? 0 : 1;
        }

        return day;
    }

    private static DateOnly? Calendar(string text, DateOnly today, DateDirection direction)
    {
        var only = DayOnly().Match(text);
        if (only.Success)
        {
            var day = Number(only, "day");
            var month = FirstOfMonth(today);
            if (only.Groups["which"].Success)
            {
                return Make(month.AddMonths(only.Groups["which"].Value == "next" ? 1 : 0), day);
            }

            // The nearest one in the right direction; a month without that day ("the 31st") is asked about.
            var other = direction == DateDirection.Future ? day < today.Day ? 1 : 0 : day > today.Day ? -1 : 0;
            return Make(month.AddMonths(other), day);
        }

        foreach (var match in new[] { Iso().Match(text), Slashes().Match(text), MonthDay().Match(text), DayMonth().Match(text) })
        {
            if (!match.Success)
            {
                continue;
            }

            var month = match.Groups["m"].Success
                ? Number(match, "m")
                : Array.FindIndex(MonthNames, name => name.StartsWith(match.Groups["month"].Value[..3], StringComparison.Ordinal)) + 1;
            if (month is < 1 or > 12)
            {
                return null;
            }

            var day = Number(match, "day");
            if (match.Groups["year"].Success)
            {
                var year = Number(match, "year");
                return Make(new DateOnly(year < 100 ? 2000 + year : Math.Max(year, 1), month, 1), day);
            }

            return WithoutYear(month, day, today, direction);
        }

        return null;
    }

    private static DateOnly? WithoutYear(int month, int day, DateOnly today, DateDirection direction)
    {
        var step = direction == DateDirection.Future ? 1 : -1;
        if (Make(new DateOnly(today.Year, month, 1), day) is not { } thisYear)
        {
            return null; // February 29 in a year without one, or February 30
        }

        var off = (today.DayNumber - thisYear.DayNumber) * step;
        if (off <= 0)
        {
            return thisYear;
        }

        return off < LikelySlipDays ? null : Make(new DateOnly(today.Year + step, month, 1), day);
    }

    private static DateOnly? Make(DateOnly month, int day) =>
        day >= 1 && day <= DateTime.DaysInMonth(month.Year, month.Month) ? new DateOnly(month.Year, month.Month, day) : null;

    private static int Number(Match match, string group) => int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);

    private static DateOnly FirstOfMonth(DateOnly day) => new(day.Year, day.Month, 1);

    private static int DaysSinceMonday(DayOfWeek day) => ((int)day + 6) % 7;
}

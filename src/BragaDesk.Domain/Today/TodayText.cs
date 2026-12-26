using System.Globalization;

namespace BragaDesk.Domain.Today;

/// <summary>The words on Today. Only facts: no label, score or probability.</summary>
public static class TodayText
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-US");

    public static string Count(int n, string one, string many) => $"{n.ToString("N0", English)} {(n == 1 ? one : many)}";

    public static string Days(int n) => Count(n, "day", "days");

    /// <summary>"today", "yesterday", "3 days ago".</summary>
    public static string Ago(int days) => days switch
    {
        <= 0 => "today",
        1 => "yesterday",
        _ => $"{Days(days)} ago",
    };

    /// <summary>US dollars as people write them: no cents when there are none.</summary>
    public static string Money(decimal value) => "$" + value.ToString(decimal.Truncate(value) == value ? "N0" : "N2", English);

    public static string Quoted(string title) => $"“{title}”";

    /// <summary>
    /// "6 things need you today · $9,200 is waiting on them. Start with Mike: the quote expires today." The money is what
    /// their open deals are worth, each deal once, and is left out when nobody entered a value. Null when there is nothing.
    /// </summary>
    /// <param name="startWith">The first name, or the company; ignored for a task on its own.</param>
    public static string? Headline(IReadOnlyList<TodayItem> items, string startWith)
    {
        if (items.Count == 0)
        {
            return null;
        }

        var one = items.Count == 1;
        var money = items.Sum(i => i.OpenValue ?? 0);
        var waiting = money > 0 ? $" · {Money(money)} is waiting on {(one ? "it" : "them")}" : string.Empty;
        var first = items[0];
        var start = first.Subject.Kind == TodaySubjectKind.Task
            ? $"{Quoted(first.Name)}: it{first.Top.Text[Quoted(first.Name).Length..]}"
            : $"{startWith}: {first.Top.Brief}";
        return $"{Count(items.Count, "thing needs", "things need")} you today{waiting}. Start with {start}.";
    }
}

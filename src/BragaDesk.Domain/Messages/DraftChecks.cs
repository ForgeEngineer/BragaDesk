using System.Globalization;
using System.Text.RegularExpressions;
using BragaDesk.Domain.Capture;

namespace BragaDesk.Domain.Messages;

/// <summary>
/// What a draft written by the AI must pass before anyone sees it: no word the owner never uses, nothing about the customer's
/// size, area or why we chose them, and no number, date, price, phone, link or email address that the AI was not given.
/// </summary>
public static partial class DraftChecks
{
    [GeneratedRegex(@"https?://[^\s<>""']+|\bwww\.[^\s<>""']+|\b(?:[a-z0-9-]+\.)+(?:com|net|org|io|co|us|biz|info|example|app|dev|ai|edu|gov|me)\b(?:/[^\s<>""']*)?", RegexOptions.IgnoreCase)]
    private static partial Regex Link();

    [GeneratedRegex(@"[\w.+-]+@[\w-]+(?:\.[\w-]+)+")]
    private static partial Regex Email();

    [GeneratedRegex(@"(?<!\d)\+?\(?\d[\d\s().-]{5,}\d(?!\d)")]
    private static partial Regex Phone();

    [GeneratedRegex(@"\b(?<month>january|february|march|april|may|june|july|august|september|october|november|december|jan|feb|mar|apr|jun|jul|aug|sept|sep|oct|nov|dec)\.? (?<day>\d{1,2})(?:st|nd|rd|th)?\b", RegexOptions.IgnoreCase)]
    private static partial Regex MonthDay();

    [GeneratedRegex(@"\b(?<day>\d{1,2})(?:st|nd|rd|th)?(?: of)? (?<month>january|february|march|april|may|june|july|august|september|october|november|december)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DayMonth();

    [GeneratedRegex(@"\b(?<m>\d{1,2})/(?<day>\d{1,2})(?:/\d{2,4})?\b")]
    private static partial Regex Slashes();

    [GeneratedRegex(@"\b\d{4}-(?<m>\d{2})-(?<day>\d{2})\b")]
    private static partial Regex Iso();

    [GeneratedRegex(@"\b(?:monday|tuesday|wednesday|thursday|friday|saturday|sunday|january|february|april|june|july|august|september|october|november|december|today|tomorrow|yesterday|tonight|(?:next|last) (?:week|month|year))\b", RegexOptions.IgnoreCase)]
    private static partial Regex DateWord();

    [GeneratedRegex(@"(?<![\w])\d[\d,]*(?:\.\d+)?(?:\s?(?:k|thousand|grand|million|hundred)\b)?", RegexOptions.IgnoreCase)]
    private static partial Regex Number();

    // "one" is left out: "one of these days" is not a number anybody can check.
    [GeneratedRegex(@"\b(?:two|three|four|five|six|seven|eight|nine|ten|eleven|twelve|thirteen|fourteen|fifteen|sixteen|seventeen|eighteen|nineteen|twenty|thirty|forty|fifty|sixty|seventy|eighty|ninety|hundreds?|thousands?|millions?|dozens?|half|double|twice)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NumberWord();

    private static readonly string[] SmallNumbers =
        ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve"];

    // CLAUDE.md §1.4: never describe a customer by size, area or why we chose them.
    [GeneratedRegex(
        @"\b(?:small(?:er)?|little|local|family|mid-?size[d]?|medium-?sized?|growing|nearby|area|neighbou?rhood)[ -](?:owned )?(?:business(?:es)?|compan(?:y|ies)|shops?|firms?|teams?|contractors?|operations?|outfits?|owners?)\b" +
        @"|\b(?:business(?:es)?|compan(?:y|ies)|shops?|firms?|teams?|contractors?) (?:of|like) (?:your|this|that) (?:size|area)\b|\b(?:a|the|your) (?:business|company|shop|firm|team)(?:'s|’s)? (?:of )?(?:your )?size\b|\byour size\b" +
        @"|\b(?:in|around|near|across) (?:the|your|our|this) (?:local )?(?:area|region|county|town|neighbou?rhood|community)\b|\b\w+ county\b|\blocally\b" +
        @"|\b(?:i|we) (?:came across|found|noticed|picked|chose|selected|discovered) (?:you|your)\b|\b(?:you|your (?:business|company)) (?:caught my|stood out|came up|fit)\b|\bbecause (?:you are|you're|you’re|your) (?:a|business|company)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex AboutThem();

    /// <summary>
    /// Everything wrong with the draft, in words the AI can act on; empty when it may be shown.
    /// </summary>
    /// <param name="draft">Subject and body together.</param>
    /// <param name="given">Every text the AI was given, and nothing else.</param>
    /// <param name="ownWords">What the user wrote themselves (the template, the instruction): how they describe someone there is their choice.</param>
    public static IReadOnlyList<string> Problems(string draft, IReadOnlyList<string> given, IReadOnlyList<string> ownWords, IReadOnlyList<string> neverUse)
    {
        var problems = new List<string>();
        foreach (var word in neverUse.Where(w => Verbatim.HasWords(draft, w)))
        {
            problems.Add($"It uses \"{word}\", which must never be used.");
        }

        foreach (var phrase in AboutThem().Matches(draft).Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!ownWords.Any(own => Verbatim.HasWords(own, phrase)))
            {
                problems.Add($"\"{phrase}\" describes the reader by size, area or why they were chosen. Leave that out.");
            }
        }

        var known = given.SelectMany(Facts).ToHashSet(StringComparer.Ordinal);
        foreach (var fact in Facts(draft).Where(f => !known.Contains(f)).Distinct(StringComparer.Ordinal))
        {
            problems.Add($"\"{fact[(fact.IndexOf(':') + 1)..]}\" is not in what you were given. Leave it out.");
        }

        return problems;
    }

    /// <summary>
    /// Every checkable fact in a text, written one way whatever the form ("$4,800" and "4.8k" are both number:4800). A day of
    /// the month counts only as that date: "December 20" does not allow "20 customers".
    /// </summary>
    internal static IEnumerable<string> Facts(string text)
    {
        var facts = new List<string>();
        text = Take(text, Email(), m => $"email:{m.Value.ToLowerInvariant().TrimEnd('.')}", facts);
        text = Take(text, Link(), m => $"link:{LinkOf(m.Value)}", facts);
        text = Take(text, Iso(), m => DateFact(int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture), m), facts);
        text = Take(text, Slashes(), m => DateFact(int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture), m), facts);
        text = Take(text, MonthDay(), m => DateFact(MonthOf(m), m), facts);
        text = Take(text, DayMonth(), m => DateFact(MonthOf(m), m), facts);
        text = Take(text, Phone(), m => $"phone:{string.Concat(m.Value.Where(char.IsAsciiDigit))}", facts);
        text = Take(text, DateWord(), m => $"day:{m.Value.ToLowerInvariant()}", facts);
        text = Take(text, Number(), m => $"number:{NumberOf(m.Value)}", facts);
        Take(text, NumberWord(), m =>
        {
            var word = m.Value.ToLowerInvariant();
            var at = Array.IndexOf(SmallNumbers, word);
            return $"number:{(at >= 0 ? at.ToString(CultureInfo.InvariantCulture) : word)}";
        }, facts);
        return facts;
    }

    // Reads the facts of one kind and blanks them out, so a phone number is not read again as three numbers.
    private static string Take(string text, Regex kind, Func<Match, string> fact, List<string> facts) =>
        kind.Replace(text, m =>
        {
            facts.Add(fact(m));
            return " | ";
        });

    private static string DateFact(int month, Match m) => $"date:{month}/{int.Parse(m.Groups["day"].Value, CultureInfo.InvariantCulture)}";

    private static int MonthOf(Match m) =>
        DateTime.ParseExact(m.Groups["month"].Value[..3], "MMM", CultureInfo.InvariantCulture).Month;

    private static string LinkOf(string link)
    {
        var text = link.ToLowerInvariant().TrimEnd('.', ',', ')', '!', '?', ';', ':', '/');
        text = text.StartsWith("https://", StringComparison.Ordinal) ? text[8..] : text.StartsWith("http://", StringComparison.Ordinal) ? text[7..] : text;
        return text.StartsWith("www.", StringComparison.Ordinal) ? text[4..] : text;
    }

    private static string NumberOf(string written)
    {
        var digits = string.Concat(written.TakeWhile(c => char.IsAsciiDigit(c) || c is ',' or '.')).Replace(",", string.Empty).TrimEnd('.');
        if (!decimal.TryParse(digits, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) || value > 1_000_000_000_000_000m)
        {
            return written;
        }

        var unit = written.TrimEnd().ToLowerInvariant();
        value *= unit.EndsWith("hundred", StringComparison.Ordinal) ? 100
            : unit.EndsWith("million", StringComparison.Ordinal) ? 1_000_000
            : unit.EndsWith('k') || unit.EndsWith("thousand", StringComparison.Ordinal) || unit.EndsWith("grand", StringComparison.Ordinal) ? 1_000 : 1;
        return value.ToString("0.############", CultureInfo.InvariantCulture);
    }
}

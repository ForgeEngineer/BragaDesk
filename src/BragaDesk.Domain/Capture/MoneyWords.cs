using System.Globalization;
using System.Text.RegularExpressions;

namespace BragaDesk.Domain.Capture;

/// <summary>
/// Reads amounts of money (US dollars) from what someone wrote, in English or Spanish: "$4,800", "8k", "4.8 grand", "five
/// thousand dollars", "15 mil dólares". An approximate amount ("around $4,800") is that amount. Ranges ("4 to 5 thousand"),
/// vague amounts ("a few thousand") and badly written ones ("$4.800") are not amounts: nothing is guessed or rounded. A
/// deposit, a discount or an hourly rate is an amount, but never the price of the job (<see cref="MoneyContext"/>).
/// </summary>
public static partial class MoneyWords
{
    /// <summary>A number with no "$", "k" or "dollars" next to it counts only from here up: "2 roofs" is not a price.</summary>
    private const decimal PlainNumberFrom = 100;

    // A digit number: not part of a phone, a date, a time, a decimal, another currency or a range.
    [GeneratedRegex(
        @"(?<![\w.,/:#€£%-])(?<!\d[\d.,]*\s*(?:k|thousand|grand|mil)?\s*[-–—]\s*\$?\s*)(?<sign>\$\s*|usd\s*)?(?<number>\d(?:[\d,]*\d)?(?:\.\d+)?)" +
        @"(?:(?<unit>k|mm?)(?![\w])|\s*(?<unit>k|thousand|grand|hundred|million|mil|millon|millones)\b)?(?:\s*(?:de\s+)?(?<name>dollars?|bucks|usd|dolares)\b)?" +
        @"(?![\w%/:]|[.,]\d|\s*[-–—]\s*\$?\s*\d|\s*(?:%|percent|euros?|pesos?|pounds?|lbs?|sq|square|feet|foot|ft|inch|miles?|hours?|hrs?|minutes?|mins?|days?|weeks?|months?|years?|am|pm)\b)",
        RegexOptions.IgnoreCase)]
    private static partial Regex Digits();

    [GeneratedRegex(@"\(?\d{3}\)?[\s.-]?\d{3}[\s.-]?\d{4}")]
    private static partial Regex Phone();

    [GeneratedRegex(@"^\d{1,3}(,\d{3})+(\.\d+)?$|^\d+(\.\d+)?$")]
    private static partial Regex WellGrouped();

    [GeneratedRegex(@"[a-z]+", RegexOptions.IgnoreCase)]
    private static partial Regex Word();

    [GeneratedRegex(@"^\s*(?<and>and|y)?(?:(?:up\s+)?to|or|through|thru|o|a|hasta)?\s+(?:(?:maybe|about|around|roughly|perhaps|even|almost|nearly|quizas|unos)\s+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Between();

    // "4-5k", "$4,000 - $5,000": the digits are not read as amounts at all, but they are a range.
    [GeneratedRegex(@"\$\s*\d[\d.,]*\s*(?:k|thousand|grand|mil)?\s*[-–—]\s*\$?\s*\d|\d[\d.,]*\s*(?:k|thousand|grand|mil)?\s*[-–—]\s*\$?\s*\d[\d.,]*\s*(?:k|thousand|grand|mil|dollars|dolares)\b", RegexOptions.IgnoreCase)]
    private static partial Regex HyphenRange();

    // Words that make a number without "$", "k" or "dollars" an amount all the same.
    [GeneratedRegex(@"\b(?:budget|price|cost|costs|worth|quote|quoted|pay|spend|presupuesto|precio|cuesta|pagar|gastar)\b(?:\s+[a-z]+){0,3}\s*:?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex MoneyCue();

    [GeneratedRegex(@"^\s*(?:%|percent|euros?|pesos?|pounds?|lbs?|sq|square|feet|foot|ft|inch|miles?|hours?|hrs?|minutes?|days?|weeks?|months?|years?|people|guests|customers|times)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NotMoneyAfter();

    private static readonly Dictionary<string, int> Small = new(StringComparer.OrdinalIgnoreCase)
    {
        ["one"] = 1, ["two"] = 2, ["three"] = 3, ["four"] = 4, ["five"] = 5, ["six"] = 6, ["seven"] = 7, ["eight"] = 8, ["nine"] = 9,
        ["ten"] = 10, ["eleven"] = 11, ["twelve"] = 12, ["thirteen"] = 13, ["fourteen"] = 14, ["fifteen"] = 15, ["sixteen"] = 16,
        ["seventeen"] = 17, ["eighteen"] = 18, ["nineteen"] = 19,
    };

    private static readonly Dictionary<string, int> Tens = new(StringComparer.OrdinalIgnoreCase)
    {
        ["twenty"] = 20, ["thirty"] = 30, ["forty"] = 40, ["fourty"] = 40, ["fifty"] = 50, ["sixty"] = 60, ["seventy"] = 70, ["eighty"] = 80, ["ninety"] = 90,
    };

    private static readonly HashSet<string> Vague = new(StringComparer.OrdinalIgnoreCase) { "half", "quarter", "couple", "few", "several", "medio", "par", "varios" };

    /// <param name="IsMoney">Clearly money, not just a number that could be: "$", "k", "dollars", or a word like "budget" before it.</param>
    private sealed record Found(decimal? Value, int Start, int End, bool IsMoney)
    {
        public bool IsRange { get; set; }

        public bool IsPart { get; set; }
    }

    /// <summary>
    /// The price in <paramref name="words"/>, only when it is one clear amount AND the same amount is in <paramref name="text"/>,
    /// what the person really wrote, as a price: not only as a deposit, a discount, a rate... Otherwise null.
    /// </summary>
    public static decimal? Read(string? words, string text)
    {
        if (string.IsNullOrWhiteSpace(words))
        {
            return null;
        }

        var said = All(words);
        return said.Count == 1 && Clear(text).Any(f => f.Value == said[0] && !f.IsPart) ? said[0] : null;
    }

    /// <summary>The words mean a deposit, a payment, a discount, a fee, a rate...: there is no price in them to ask about.</summary>
    public static bool IsPartOnly(string words, string text)
    {
        var said = All(words);
        return MoneyContext.HasPartWord(Accents.Remove(words)) || (said.Count == 1 && Clear(text).Where(f => f.Value == said[0]).ToList() is { Count: > 0 } there && there.All(f => f.IsPart));
    }

    /// <summary>
    /// The amount to ask about when nobody said which one is the price: the only one in the text, and neither a range nor a
    /// deposit, a discount, a rate... Otherwise null.
    /// </summary>
    public static decimal? OnlyPrice(string text)
    {
        var amounts = Find(text).Where(f => f.IsMoney).ToList();
        return amounts.Count > 0 && !HyphenRange().IsMatch(text)
            && amounts.All(f => f is { Value: not null, IsRange: false, IsPart: false } && f.Value == amounts[0].Value)
                ? amounts[0].Value
                : null;
    }

    /// <summary>Every clear amount in the text, in order.</summary>
    public static IReadOnlyList<decimal> All(string text) => Clear(text).Select(f => f.Value!.Value).ToList();

    private static IEnumerable<Found> Clear(string text) => Find(text).Where(f => f is { Value: not null, IsRange: false });

    private static List<Found> Find(string written)
    {
        var text = Accents.Remove(written); // one character for one: the positions stay
        var found = FromDigits(text).Concat(FromWords(text)).Concat(SpanishNumbers.Find(text).Select(n =>
            new Found(NotMoneyAfter().IsMatch(text[n.End..]) ? null : n.Value, n.Start, n.End, n.Value is not null))).OrderBy(f => f.Start).ToList();
        for (var i = 1; i < found.Count; i++)
        {
            var (first, second) = (found[i - 1], found[i]);
            var between = second.Start > first.End ? Between().Match(text[first.End..second.Start]) : Match.Empty;
            var isRange = between.Success && between.Value.Trim().Length > 0
                && (!between.Groups["and"].Success || LastWords(text[..first.Start]).Any(w => w.ToLowerInvariant() is "between" or "entre"));
            if (isRange)
            {
                var isMoney = first.IsMoney || second.IsMoney;
                found[i - 1] = first with { IsMoney = isMoney, IsRange = true };
                found[i] = second with { IsMoney = isMoney, IsRange = true };
            }
        }

        for (var i = 0; i < found.Count; i++)
        {
            var (from, to) = (i == 0 ? 0 : found[i - 1].End, i == found.Count - 1 ? text.Length : found[i + 1].Start);
            found[i].IsPart = MoneyContext.IsPart(text[Math.Min(from, found[i].Start)..found[i].Start], text[found[i].End..Math.Max(to, found[i].End)]);
        }

        return found;
    }

    private static IEnumerable<string> LastWords(string before) => Word().Matches(before).Select(m => m.Value).TakeLast(3);

    // A number that is not an amount (too small, badly written) still comes back, with no value: it may start a range.
    private static IEnumerable<Found> FromDigits(string text)
    {
        var phones = Phone().Matches(text).Select(m => (m.Index, End: m.Index + m.Length)).ToList();
        foreach (Match match in Digits().Matches(text))
        {
            var (start, end) = (match.Index, match.Index + match.Length);
            if (!phones.Any(p => start < p.End && end > p.Index))
            {
                var isMarked = match.Groups["sign"].Success || match.Groups["name"].Success || match.Groups["unit"].Success;
                yield return new Found(Value(match), start, end, isMarked || (Value(match) is not null && MoneyCue().IsMatch(text[..start])));
            }
        }
    }

    private static decimal? Value(Match match)
    {
        var number = match.Groups["number"].Value;
        if (!WellGrouped().IsMatch(number) || number.Replace(",", string.Empty).Length > 15
            || !decimal.TryParse(number.Replace(",", string.Empty), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
        {
            return null;
        }

        var unit = match.Groups["unit"].Value.ToLowerInvariant();
        value *= unit switch { "k" or "thousand" or "grand" or "mil" => 1_000, "hundred" => 100, "m" or "mm" or "million" or "millon" or "millones" => 1_000_000, _ => 1 };
        var isMoney = match.Groups["sign"].Success || match.Groups["name"].Success || unit.Length > 0;
        return decimal.Round(value, 2) != value || (unit.Length == 0 && Decimals(number) > 2) || (!isMoney && value < PlainNumberFrom) ? null : value;
    }

    private static int Decimals(string number) => number.Contains('.') ? number.Length - number.IndexOf('.') - 1 : 0;

    private static IEnumerable<Found> FromWords(string text)
    {
        var words = Word().Matches(text).ToList();
        for (var i = 0; i < words.Count;)
        {
            if (!StartsNumber(words, i))
            {
                i++;
                continue;
            }

            var (value, next) = ReadNumber(text, words, i);
            var before = i > 1 && words[i - 1].Value.Equals("of", StringComparison.OrdinalIgnoreCase) ? i - 2 : i - 1; // "a quarter of a million"
            var isVague = before >= 0 && Vague.Contains(words[before].Value) && IsNext(text, words[i - 1], words[i]);
            var isNamed = next < words.Count && words[next].Value.ToLowerInvariant() is "dollars" or "dollar" or "bucks" && IsNext(text, words[next - 1], words[next]);
            var hasScale = value >= 100;
            var last = isNamed ? words[next] : words[next - 1];
            var end = last.Index + last.Length;
            var isAmount = !isVague && (isNamed || (hasScale && !NotMoneyAfter().IsMatch(text[end..])));
            yield return new Found(isAmount ? value : null, words[i].Index, end, isAmount && (isNamed || value >= 1_000 || MoneyCue().IsMatch(text[..words[i].Index])));
            i = next;
        }
    }

    private static bool StartsNumber(List<Match> words, int i) =>
        Small.ContainsKey(words[i].Value) || Tens.ContainsKey(words[i].Value)
        || (words[i].Value.Equals("a", StringComparison.OrdinalIgnoreCase) && i + 1 < words.Count && Scale(words[i + 1].Value) > 0);

    // "forty-eight hundred", "five thousand two hundred and fifty", "four and a half thousand", "a thousand".
    private static (decimal Value, int Next) ReadNumber(string text, List<Match> words, int i)
    {
        decimal total = 0, part = 0;
        var last = -1; // the kind of the last word: 0 unit, 1 ten, 2 scale
        var first = i;
        for (; i < words.Count && (i == first || IsNext(text, words[i - 1], words[i])); i++)
        {
            var word = words[i].Value;
            if (Small.TryGetValue(word, out var small) && last != 0 && !(last == 1 && small > 9))
            {
                part += small;
                last = 0;
            }
            else if (Tens.TryGetValue(word, out var ten) && last is not (0 or 1))
            {
                part += ten;
                last = 1;
            }
            else if (Scale(word) is var scale and > 0)
            {
                if (scale == 100)
                {
                    part *= 100;
                }
                else
                {
                    total += part * scale;
                    part = 0;
                }

                last = 2;
            }
            else if (i == first)
            {
                part = 1; // "a thousand"
            }
            else if (word.Equals("and", StringComparison.OrdinalIgnoreCase) && i + 1 < words.Count)
            {
                var isHalf = i + 3 < words.Count && words[i + 1].Value.Equals("a", StringComparison.OrdinalIgnoreCase)
                    && words[i + 2].Value.Equals("half", StringComparison.OrdinalIgnoreCase) && Scale(words[i + 3].Value) > 0;
                if (isHalf)
                {
                    part += 0.5m;
                    last = 0;
                    i += 2;
                }
                else if (last != 2 || !(Small.ContainsKey(words[i + 1].Value) || Tens.ContainsKey(words[i + 1].Value)))
                {
                    break;
                }
            }
            else
            {
                break;
            }
        }

        return (total + part, i);
    }

    private static int Scale(string word) => word.ToLowerInvariant() switch { "hundred" => 100, "thousand" or "grand" => 1_000, "million" => 1_000_000, _ => 0 };

    // Only spaces or a hyphen between them: a comma or a full stop ends the number.
    private static bool IsNext(string text, Match before, Match after) =>
        text[(before.Index + before.Length)..after.Index].All(c => char.IsWhiteSpace(c) || c == '-');
}

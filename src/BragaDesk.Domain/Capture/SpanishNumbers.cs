using System.Text.RegularExpressions;

namespace BragaDesk.Domain.Capture;

/// <summary>Amounts in Spanish words: "cinco mil dólares", "mil quinientos", "treinta y cinco mil". The text comes without accents.</summary>
internal static partial class SpanishNumbers
{
    [GeneratedRegex(@"[a-z]+", RegexOptions.IgnoreCase)]
    private static partial Regex Word();

    private static readonly Dictionary<string, int> Values = new(StringComparer.OrdinalIgnoreCase)
    {
        ["un"] = 1, ["uno"] = 1, ["una"] = 1, ["dos"] = 2, ["tres"] = 3, ["cuatro"] = 4, ["cinco"] = 5, ["seis"] = 6, ["siete"] = 7, ["ocho"] = 8,
        ["nueve"] = 9, ["diez"] = 10, ["once"] = 11, ["doce"] = 12, ["trece"] = 13, ["catorce"] = 14, ["quince"] = 15, ["dieciseis"] = 16,
        ["diecisiete"] = 17, ["dieciocho"] = 18, ["diecinueve"] = 19, ["veinte"] = 20, ["veintiun"] = 21, ["veintiuno"] = 21, ["veintidos"] = 22,
        ["veintitres"] = 23, ["veinticuatro"] = 24, ["veinticinco"] = 25, ["veintiseis"] = 26, ["veintisiete"] = 27, ["veintiocho"] = 28,
        ["veintinueve"] = 29, ["treinta"] = 30, ["cuarenta"] = 40, ["cincuenta"] = 50, ["sesenta"] = 60, ["setenta"] = 70, ["ochenta"] = 80,
        ["noventa"] = 90, ["cien"] = 100, ["ciento"] = 100, ["doscientos"] = 200, ["trescientos"] = 300, ["cuatrocientos"] = 400,
        ["quinientos"] = 500, ["seiscientos"] = 600, ["setecientos"] = 700, ["ochocientos"] = 800, ["novecientos"] = 900,
    };

    /// <summary>Null for a number that is no clear amount ("un par de mil", "dos"): it may still be one end of a range.</summary>
    public static IEnumerable<(decimal? Value, int Start, int End)> Find(string text)
    {
        var words = Word().Matches(text).ToList();
        for (var i = 0; i < words.Count;)
        {
            var first = i;
            decimal total = 0, part = 0;
            var smallest = int.MaxValue; // what may still be added: after "ochocientos" only less than 100
            var (hasMillions, hasThousands) = (false, false);
            for (; i < words.Count && (i == first || IsNext(text, words[i - 1], words[i])); i++)
            {
                var word = words[i].Value.ToLowerInvariant();
                if (Values.TryGetValue(word, out var value) && value < smallest)
                {
                    part += value;
                    smallest = value >= 100 ? 100 : value >= 30 ? 10 : 0;
                }
                else if (word == "mil" && !hasThousands)
                {
                    (total, part, smallest, hasThousands) = (total + (part == 0 ? 1 : part) * 1_000, 0, 1_000, true);
                }
                else if (word is "millon" or "millones" && part > 0 && !hasMillions && !hasThousands)
                {
                    (total, part, smallest, hasMillions) = (part * 1_000_000, 0, 1_000, true);
                }
                else if (word != "y" || smallest != 10 || i + 1 >= words.Count || !Values.TryGetValue(words[i + 1].Value, out var unit) || unit > 9)
                {
                    break;
                }
            }

            if (i == first)
            {
                i++;
                continue;
            }

            // "15 mil" is a number in digits.
            if (text[..words[first].Index].TrimEnd() is { Length: > 0 } before && char.IsAsciiDigit(before[^1]))
            {
                continue;
            }

            var next = i < words.Count && words[i].Value.Equals("de", StringComparison.OrdinalIgnoreCase) ? i + 1 : i;
            var isNamed = next < words.Count && words[next].Value.Equals("dolares", StringComparison.OrdinalIgnoreCase);
            var isVague = first > 0 && (words[first - 1].Value.ToLowerInvariant() is "medio" or "varios"
                || (first > 1 && words[first - 1].Value.Equals("de", StringComparison.OrdinalIgnoreCase) && words[first - 2].Value.Equals("par", StringComparison.OrdinalIgnoreCase)));
            var isJustMil = i - first == 1 && words[first].Value.Equals("mil", StringComparison.OrdinalIgnoreCase); // "mil gracias"
            var last = isNamed ? words[next] : words[i - 1];
            yield return (!isVague && (isNamed || (total + part >= 1_000 && !isJustMil)) ? total + part : null, words[first].Index, last.Index + last.Length);
        }
    }

    private static bool IsNext(string text, Match before, Match after) => string.IsNullOrWhiteSpace(text[(before.Index + before.Length)..after.Index]);
}

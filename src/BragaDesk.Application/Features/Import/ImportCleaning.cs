using System.Text.RegularExpressions;
using BragaDesk.Domain.Entities;

namespace BragaDesk.Application.Features.Import;

/// <summary>Pure cleaning rules for imported values (CLAUDE.md §1.8).</summary>
public static partial class ImportCleaning
{
    private const string Ellipsis = "…";

    /// <summary>
    /// US numbers become 704-555-0111, from (704) 555-0111, 7045550111, +17045550111 and similar. Anything else (other
    /// countries, extensions, words) stays as it came.
    /// </summary>
    public static string? Phone(string? value)
    {
        if (Text(value) is not { } text)
        {
            return null;
        }

        var match = UsPhone().Match(text);
        return match.Success ? $"{match.Groups[1].Value}-{match.Groups[2].Value}-{match.Groups[3].Value}" : text;
    }

    /// <summary>Drops the query string and fragment (ad-tracking links).</summary>
    public static string? Website(string? value)
    {
        if (Text(value) is not { } text)
        {
            return null;
        }

        var end = text.IndexOfAny(['?', '#']);
        return Text(end < 0 ? text : text[..end]);
    }

    /// <summary>What two spellings of one website share: no scheme, www, query or trailing slash; lower-case. Null when there is none.</summary>
    public static string? WebsiteKey(string? value)
    {
        if (Website(value)?.ToLowerInvariant() is not { } key)
        {
            return null;
        }

        key = SchemeAndWww().Replace(key, string.Empty).TrimEnd('/', ' ');
        return key.Length == 0 ? null : key;
    }

    /// <summary>Names match trimmed and case-insensitively.</summary>
    public static string NameKey(string name) => name.Trim().ToUpperInvariant();

    /// <summary>"2-Hiring now" → "hiring now". Null when blank.</summary>
    public static string? SegmentTag(string? value) =>
        Text(value) is { } text ? Text(LeadingNumber().Replace(text, string.Empty))?.ToLowerInvariant() : null;

    /// <summary>"VIP; Downtown" → "vip" and "downtown".</summary>
    public static IEnumerable<string> Tags(string? value) =>
        (value ?? string.Empty).Split([',', ';', '|', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(t => t.ToLowerInvariant());

    /// <summary>"High" → "confidence-high" (also "High - on the website"). Null for anything but high, medium or low.</summary>
    public static string? ConfidenceTag(string? value)
    {
        var match = Confidence().Match(value ?? string.Empty);
        return match.Success ? "confidence-" + match.Groups[1].Value.ToLowerInvariant() : null;
    }

    /// <summary>True when two names are the same person: letters and digits only, any case.</summary>
    public static bool SameName(string left, string right) =>
        string.Equals(LettersAndDigits(left), LettersAndDigits(right), StringComparison.OrdinalIgnoreCase);

    /// <summary>Trimmed text; blank becomes null.</summary>
    public static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>
    /// The import note: one "Label: value" line per filled value, in the given order. When it would be longer than an
    /// activity summary may be, values are shortened in <see cref="NoteLine.ShortenOrder"/> order until it fits.
    /// Null when every value is blank.
    /// </summary>
    public static string? Note(IEnumerable<NoteLine> lines, int maxLength = Activity.SummaryMaxLength)
    {
        var kept = lines.Where(l => Text(l.Value) is not null).Select(l => l with { Value = Text(l.Value) }).ToList();

        foreach (var line in kept.OrderBy(l => l.ShortenOrder).ToList())
        {
            var overflow = Render(kept).Length - maxLength;
            if (overflow <= 0)
            {
                break;
            }

            var index = kept.IndexOf(line);
            if (Shorten(line.Value!, line.Value!.Length - overflow) is { } shorter)
            {
                kept[index] = line with { Value = shorter };
            }
            else
            {
                kept.RemoveAt(index);
            }
        }

        return kept.Count == 0 ? null : Render(kept);
    }

    // At most maxLength characters including the ellipsis, cut after a whole item of a list when there is one.
    private static string? Shorten(string value, int maxLength)
    {
        if (maxLength <= Ellipsis.Length)
        {
            return null;
        }

        var cut = value[..(maxLength - Ellipsis.Length)];
        var separator = cut.LastIndexOfAny([' ', '\n', ';', ',', '|']);
        if (separator > 0)
        {
            cut = cut[..separator];
        }
        else if (char.IsHighSurrogate(cut[^1]))
        {
            cut = cut[..^1]; // never half a character
        }

        cut = cut.TrimEnd(' ', '\r', '\n', ';', ',', '|');
        return cut.Length == 0 ? null : cut + Ellipsis;
    }

    private static string Render(IEnumerable<NoteLine> lines) => string.Join('\n', lines.Select(l => $"{l.Label}: {l.Value}"));

    private static string LettersAndDigits(string value) => string.Concat(value.Where(char.IsLetterOrDigit));

    [GeneratedRegex(@"^(?:\+?1[\s.-]*)?\(?([2-9][0-9]{2})\)?[\s.-]*([2-9][0-9]{2})[\s.-]*([0-9]{4})$")]
    private static partial Regex UsPhone();

    [GeneratedRegex(@"^(?:https?://)?(?:www\.)?")]
    private static partial Regex SchemeAndWww();

    [GeneratedRegex(@"^\s*[0-9]+\s*[-–—.):]\s*")]
    private static partial Regex LeadingNumber();

    [GeneratedRegex(@"^\s*(high|medium|low)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Confidence();
}

/// <summary>A labelled line of the import note. The lowest <see cref="ShortenOrder"/> is shortened first.</summary>
public sealed record NoteLine(string Label, string? Value, int ShortenOrder);

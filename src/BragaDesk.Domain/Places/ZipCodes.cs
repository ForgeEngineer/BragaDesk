using System.Text.RegularExpressions;

namespace BragaDesk.Domain.Places;

/// <summary>US ZIP codes: always text, never a number, because many begin with 0.</summary>
public static partial class ZipCodes
{
    public const int MaxLength = 20;

    /// <summary>"282021234" and "28202 1234" → "28202-1234". Anything else stays as it was typed; blank is null.</summary>
    public static string? Clean(string? value)
    {
        var text = value?.Trim();
        return string.IsNullOrEmpty(text) ? null : Pattern().Match(text) is { Success: true } m && m.Groups[2].Success ? $"{m.Groups[1].Value}-{m.Groups[2].Value}" : text;
    }

    /// <summary>
    /// Excel keeps "02134" as the number 2134. Three or four digits get their zeros back, and so do seven or eight, which were
    /// a ZIP+4.
    /// </summary>
    public static string? FromSpreadsheet(string? value)
    {
        var text = value?.Trim() ?? string.Empty;
        return Clean(text.All(char.IsAsciiDigit)
            ? text.Length switch { 3 or 4 => text.PadLeft(5, '0'), 7 or 8 => text.PadLeft(9, '0'), _ => text }
            : ShortWithFour().IsMatch(text) ? text.PadLeft(10, '0') : text);
    }

    /// <summary>The five digits that say where it is. Null when it isn't written like a ZIP code.</summary>
    public static string? FiveDigits(string? value) => Pattern().Match(value?.Trim() ?? string.Empty) is { Success: true } m ? m.Groups[1].Value : null;

    [GeneratedRegex(@"^([0-9]{5})(?:[\s\-]*([0-9]{4}))?$")]
    private static partial Regex Pattern();

    [GeneratedRegex(@"^[0-9]{3,4}-[0-9]{4}$")]
    private static partial Regex ShortWithFour();
}

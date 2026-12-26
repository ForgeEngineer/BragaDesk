using System.Globalization;
using System.Text;

namespace BragaDesk.Domain.Capture;

internal static class Accents
{
    /// <summary>"dólares" → "dolares". One character for one, so a position in the result is the same position in the text.</summary>
    public static string Remove(string text) => string.Create(text.Length, text, (result, source) =>
    {
        for (var i = 0; i < source.Length; i++)
        {
            var c = source[i];
            result[i] = c < 128 || char.IsSurrogate(c) ? c : c.ToString().Normalize(NormalizationForm.FormD) is { Length: > 1 } parts
                && CharUnicodeInfo.GetUnicodeCategory(parts[1]) == UnicodeCategory.NonSpacingMark ? parts[0] : c;
        }
    });
}

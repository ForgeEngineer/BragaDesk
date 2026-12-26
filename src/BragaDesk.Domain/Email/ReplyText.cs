using System.Text.RegularExpressions;

namespace BragaDesk.Domain.Email;

/// <param name="New">What they wrote this time.</param>
/// <param name="Earlier">The older messages under it (or between its lines), or null.</param>
public sealed record SplitText(string New, string? Earlier);

/// <summary>
/// Tells what someone wrote now from the older messages their mail program put with it. Knows how Gmail, Outlook and Apple Mail
/// quote, in English and Spanish. Nothing is lost: what is not new is in <see cref="SplitText.Earlier"/>.
/// </summary>
public static partial class ReplyText
{
    // "On Tue, Dec 1, 2026 at 3:04 PM Sam <a@b.example> wrote:" and "El mar, 1 dic 2026 a las 15:04, Sam (<a@b.example>) escribió:".
    [GeneratedRegex(@"\A[>\s*_]*(?:On\b.{6,400}\bwrote|El\b.{6,400}\bescribi[oó])\s*:[\s*_]*\z", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Attribution();

    [GeneratedRegex(@"\A[>\s*_]*(?:On|El)\b.*\d", RegexOptions.IgnoreCase)]
    private static partial Regex AttributionStart();

    [GeneratedRegex(@"\A[\s*_]*-{2,}\s*(?:Original Message|Original Appointment|Forwarded message|Mensaje original|Mensaje reenviado)\s*-{2,}[\s*_]*\z", RegexOptions.IgnoreCase)]
    private static partial Regex Divider();

    [GeneratedRegex(@"\A[\s*_]*(?:From|De)\s*:[\s*_]*\S", RegexOptions.IgnoreCase)]
    private static partial Regex HeaderFrom();

    [GeneratedRegex(@"\A[\s*_]*(?:Sent|Date|To|Cc|Subject|Enviado(?: el)?|Fecha|Para|CC|Asunto)\s*:", RegexOptions.IgnoreCase)]
    private static partial Regex HeaderOther();

    [GeneratedRegex(@"\A\s*_{10,}\s*\z")]
    private static partial Regex Rule();

    public static SplitText Split(string? text)
    {
        var lines = (text ?? string.Empty).ReplaceLineEndings("\n").Split('\n');
        var fresh = new List<string>();
        int? first = null; // where the older messages begin
        for (var i = 0; i < lines.Length; i++)
        {
            var marker = AttributionLength(lines, i);
            if (IsHeaderBlock(lines, i))
            {
                // Outlook puts everything older under this, without any mark on the lines: from here on nothing is new.
                first ??= i;
                break;
            }

            if (marker > 0 || IsQuoted(lines[i]))
            {
                first ??= i;
                i += Math.Max(0, marker - 1);
                continue;
            }

            fresh.Add(lines[i]);
        }

        var written = string.Join('\n', fresh).Trim();
        if (first is not { } start)
        {
            return new(written, null);
        }

        // Answers between the quoted lines make no sense without them: then the older part is shown from the first quoted line.
        var earlier = string.Join('\n', lines[start..]).Trim();
        return new(written, earlier.Length == 0 ? null : earlier);
    }

    private static bool IsQuoted(string line) => line.TrimStart(' ', '\t', '\u00A0').StartsWith('>');

    // Mail programs break the long line, so up to four lines are read together.
    private static int AttributionLength(string[] lines, int at)
    {
        if (!AttributionStart().IsMatch(lines[at]))
        {
            return 0;
        }

        var joined = string.Empty;
        for (var n = 1; n <= 4 && at + n <= lines.Length; n++)
        {
            if (n > 1 && string.IsNullOrWhiteSpace(lines[at + n - 1]))
            {
                return 0;
            }

            joined += " " + lines[at + n - 1];
            if (Attribution().IsMatch(joined))
            {
                return n;
            }
        }

        return 0;
    }

    private static bool IsHeaderBlock(string[] lines, int at)
    {
        if (Divider().IsMatch(lines[at]))
        {
            return true;
        }

        var from = at;
        if (Rule().IsMatch(lines[at]))
        {
            do
            {
                from++;
            }
            while (from < lines.Length && string.IsNullOrWhiteSpace(lines[from]));
        }

        // "From:" alone is something people write; with two more of these lines right under it, it is a header.
        return from < lines.Length && HeaderFrom().IsMatch(lines[from])
            && lines.Skip(from + 1).Where(l => !string.IsNullOrWhiteSpace(l)).Take(5).Count(l => HeaderOther().IsMatch(l)) >= 2;
    }
}

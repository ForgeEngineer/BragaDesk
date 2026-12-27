using System.Text.RegularExpressions;
using BragaDesk.Domain.Messages;

namespace BragaDesk.Domain.Capture;

/// <summary>A user of the account other than the one who is typing.</summary>
public sealed record Teammate(Guid Id, string Name);

/// <summary>
/// Finds teammates in what somebody typed, by our own code: their names never go to the AI. Whole words of the full name or the
/// first name, without looking at accents; never inside an email address or a link.
/// </summary>
public static class TeammateNames
{
    /// <summary>What the AI reads instead of a name.</summary>
    public const string Instead = "a colleague";

    // First names that are everyday words too: only with a capital letter are they a name.
    private static readonly HashSet<string> EverydayWords = new(
        [
            "will", "mark", "may", "grace", "hope", "faith", "joy", "art", "bill", "pat", "drew", "chase", "grant", "frank", "dawn", "june", "april",
            "august", "summer", "sue", "jack", "rich", "guy", "rob", "rose", "ray", "gene", "miles", "page", "sky", "dean", "earnest", "sol", "luz", "paz",
        ], StringComparer.OrdinalIgnoreCase);

    /// <summary>The teammates a text names, in the order of <paramref name="team"/>.</summary>
    public static IReadOnlyList<Guid> In(string text, IReadOnlyList<Teammate> team)
    {
        var plain = Accents.Remove(text);
        return team.Where(t => Forms(t).Any(form => Pattern(form).IsMatch(plain))).Select(t => t.Id).ToList();
    }

    /// <summary>The text for the AI.</summary>
    /// <param name="isCustomer">A name that a customer has as well stays: it is them the text may be about.</param>
    public static string Hide(string text, IReadOnlyList<Teammate> team, Func<string, bool> isCustomer)
    {
        // Full names before first names, so nothing of "Ana Lima" is left behind.
        foreach (var form in team.SelectMany(Forms).Distinct(StringComparer.OrdinalIgnoreCase).OrderByDescending(f => f.Length).Where(f => !isCustomer(f)))
        {
            foreach (var found in Pattern(form).Matches(Accents.Remove(text)).Reverse())
            {
                text = string.Concat(text.AsSpan(0, found.Index), Instead, text.AsSpan(found.Index + found.Length));
            }
        }

        return text;
    }

    /// <summary>A title the AI wrote, with the name back in it when it can only be one.</summary>
    public static string Show(string title, string name) =>
        Regex.Replace(title, $@"\b{Instead}\b", _ => name, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static IEnumerable<string> Forms(Teammate teammate)
    {
        var full = string.Join(' ', teammate.Name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var first = MessageText.FirstName(full);
        return new[] { full, first }.OfType<string>().Where(f => f.Length > 1).Select(Accents.Remove).Distinct();
    }

    private static Regex Pattern(string form)
    {
        var words = string.Join(@"\s+", form.Split(' ').Select(Regex.Escape));
        var options = RegexOptions.CultureInvariant | (EverydayWords.Contains(form) ? RegexOptions.None : RegexOptions.IgnoreCase);
        return new Regex($@"(?<![\w@./\-]){words}(?![\w@/\-]|\.\w)", options);
    }
}

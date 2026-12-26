using System.Text.RegularExpressions;

namespace BragaDesk.Domain.Messages;

/// <summary>
/// The end of every email: the postal address, then the opt-out sentence. The only place it is made. Whether it is added never
/// depends on what the message says.
/// </summary>
public static partial class EmailFooter
{
    // Ways people write it themselves. Only used for a note in Settings, never when sending.
    [GeneratedRegex(
        @"\bno thanks\b|\bunsubscribe\b|\bopt(?:ing)?[ -]?out\b|\b(?:won't|will not|stop|not) (?:write|writing|email|emailing|contact|contacting) (?:to )?(?:you )?again\b|\brather not hear\b|\bstop (?:emailing|writing)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex OptOut();

    [GeneratedRegex(@"\b[A-Z]{2},? \d{5}(?:-\d{4})?\b|\bP\.? ?O\.? Box \d", RegexOptions.IgnoreCase)]
    private static partial Regex Address();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    /// <summary>Null without a postal address: then there is no footer, and no email can go out.</summary>
    public static string? Build(string? postalAddress, string optOutSentence) =>
        string.IsNullOrWhiteSpace(postalAddress) ? null : $"{postalAddress.Trim().ReplaceLineEndings("\n")}\n\n{optOutSentence.Trim()}";

    /// <summary>The whole text, as it goes out.</summary>
    public static string Append(string body, string? footer) => footer is null ? body : $"{body}\n\n{footer}";

    /// <summary>An older template that seems to have its own address or opt-out sentence, which the app now adds by itself.</summary>
    public static bool IsAlreadyIn(string body, string? postalAddress, string optOutSentence)
    {
        var text = Flat(body);
        return OptOut().IsMatch(text) || Address().IsMatch(text)
            || text.Contains(Flat(optOutSentence), StringComparison.OrdinalIgnoreCase)
            || (postalAddress ?? string.Empty).Split('\n').Select(Flat).Any(line => line.Length >= 8 && text.Contains(line, StringComparison.OrdinalIgnoreCase));
    }

    private static string Flat(string text) => Spaces().Replace(text.Replace('’', '\''), " ").Trim();
}

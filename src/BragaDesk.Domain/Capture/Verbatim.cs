using System.Text.RegularExpressions;

namespace BragaDesk.Domain.Capture;

/// <summary>Whether something the AI returned really is in what the person wrote.</summary>
public static partial class Verbatim
{
    private const int PhoneMinDigits = 7;
    private const int PhoneMaxDigits = 15;

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"[\w.+-]+@[\w-]+(?:\.[\w-]+)+")]
    private static partial Regex Address();

    [GeneratedRegex(@"https?://\S+|\bwww\.\S+|(?<![\w.-])(?:[a-z0-9-]+\.)+(?:com|net|org|biz|info|us|io|co|example|app|dev|ai|me|mx|es|shop|store|site|online)\b(?:/\S*)?", RegexOptions.IgnoreCase)]
    private static partial Regex Website();

    [GeneratedRegex(@"^[ \t>*]*(?:from|de)[ \t]*:(?<rest>.+)$", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex FromLine();

    /// <summary>
    /// The name is written in the text, and not only as a piece of an email address or a website: "karen@pinecrest.example"
    /// doesn't say that the company is called Pinecrest.
    /// </summary>
    public static bool HasName(string text, string? name) => HasWords(Website().Replace(Address().Replace(text, " | "), " | "), name);

    /// <summary>The words are in the text as whole words; upper and lower case, spacing and curly quotes don't matter.</summary>
    public static bool HasWords(string text, string? words)
    {
        if (string.IsNullOrWhiteSpace(words))
        {
            return false;
        }

        return IndexOf(Fold(text), Fold(words), c => char.IsLetterOrDigit(c));
    }

    /// <summary>The phone number, character by character as written, or null.</summary>
    public static string? Phone(string text, string? phone)
    {
        var value = phone?.Trim();
        var digits = value?.Count(char.IsAsciiDigit) ?? 0;
        return digits is >= PhoneMinDigits and <= PhoneMaxDigits
            && value!.All(c => char.IsAsciiDigit(c) || " ()+-./extEXT#".Contains(c))
            && IndexOf(text, value!, char.IsAsciiDigit)
                ? value
                : null;
    }

    /// <summary>The email address, character by character as written, or null.</summary>
    public static string? Email(string text, string? email)
    {
        var value = email?.Trim();
        var at = value?.IndexOf('@') ?? -1;
        return at > 0 && at == value!.LastIndexOf('@') && value[at..].Contains('.') && !value.Any(char.IsWhiteSpace)
            && IndexOf(text, value, c => char.IsLetterOrDigit(c) || c is '@' or '+' or '_' or '-', c => char.IsLetterOrDigit(c) || c is '@' or '_' or '-')
                ? value
                : null;
    }

    /// <summary>The address in the first "From:" line of a pasted email, or null.</summary>
    public static string? Sender(string text) =>
        FromLine().Match(text) is { Success: true } line && Address().Match(line.Groups["rest"].Value) is { Success: true } address ? address.Value : null;

    /// <summary>Whether the text holds a pasted email with its "From:" line.</summary>
    internal static int? FromLineAt(string text) => FromLine().Match(text) is { Success: true } line && line.Value.Contains('@') ? line.Index : null;

    private static bool IndexOf(string text, string value, Func<char, bool> joinsBefore, Func<char, bool>? joinsAfter = null)
    {
        for (var at = text.IndexOf(value, StringComparison.Ordinal); at >= 0; at = text.IndexOf(value, at + 1, StringComparison.Ordinal))
        {
            var end = at + value.Length;
            if ((at == 0 || !joinsBefore(text[at - 1])) && (end == text.Length || !(joinsAfter ?? joinsBefore)(text[end])))
            {
                return true;
            }
        }

        return false;
    }

    private static string Fold(string text) =>
        Spaces().Replace(text.Replace('’', '\'').Replace('‘', '\'').Replace('“', '"').Replace('”', '"'), " ").Trim().ToLowerInvariant();
}

using System.Text.RegularExpressions;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Domain.Messages;

/// <summary>What the placeholders stand for. Null or blank where there is nothing.</summary>
public sealed record MessageValues(string? PersonName, string? Company, string? MyName, string? MyBusiness, string? WhatWeDo, string? Website);

/// <summary>The placeholders of message templates.</summary>
public static partial class MessageText
{
    /// <summary>What the user noticed about the reader. Never filled in by the server or the AI: it stays until the user's own text takes its place.</summary>
    public const string Observation = "{Observation}";

    private const string FirstNameToken = "{FirstName}";
    private const string WebsiteToken = "{Website}";

    public static readonly IReadOnlyList<string> Placeholders =
        [FirstNameToken, "{Company}", "{MyName}", "{MyBusiness}", "{WhatWeDo}", WebsiteToken, Observation];

    // In the order they are named to the user. The website is not here: an empty one is simply left out.
    private static readonly (MessagePiece Piece, string Token)[] Needed =
    [
        (MessagePiece.Observation, Observation),
        (MessagePiece.WhatWeDo, "{WhatWeDo}"),
        (MessagePiece.MyName, "{MyName}"),
        (MessagePiece.MyBusiness, "{MyBusiness}"),
        (MessagePiece.Company, "{Company}"),
        (MessagePiece.FirstName, FirstNameToken),
    ];

    [GeneratedRegex(@"\{[^{}]*\}")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\A\{\s*PostalAddress\s*\}\z", RegexOptions.IgnoreCase)]
    private static partial Regex PostalAddress();

    // "Hi {FirstName}," at the start of a line. Anything else around the name ("Hi {FirstName} and team") is not only a greeting.
    [GeneratedRegex(
        @"^(?<lead>[ \t]*)(?:hi|hello|hey|dear|greetings|good (?:morning|afternoon|evening)),?[ \t]+\{FirstName\}(?:(?<end>[,!.:]|[ \t]*[-–—](?=\s))|(?=[ \t]*\r?$))",
        RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex Greeting();

    [GeneratedRegex(@"[ \t\u00A0]*·[ \t\u00A0]*\{Website\}")]
    private static partial Regex WebsiteAfterDot();

    /// <summary>
    /// What is wrong with the text's placeholders, or null. Anything in braces must be one of <see cref="Placeholders"/>,
    /// written exactly so, and a brace on its own is refused too: neither can ever reach a customer as raw text.
    /// </summary>
    public static string? Problem(string? text)
    {
        if (text is null)
        {
            return null;
        }

        var known = string.Join(", ", Placeholders);
        var unknown = Placeholder().Matches(text).Select(m => m.Value).FirstOrDefault(p => !Placeholders.Contains(p));
        if (unknown is not null)
        {
            return PostalAddress().IsMatch(unknown) ? "The app adds your address by itself." : $"{unknown} is not a placeholder. Use {known}.";
        }

        return Placeholder().Replace(text, string.Empty).IndexOfAny(['{', '}']) >= 0
            ? $"A {{ or }} is on its own. Braces are only for {known}."
            : null;
    }

    /// <summary>
    /// Fills in the placeholders, in one pass: braces inside a value (a company's name) are left alone. One with nothing to
    /// put there stays as it is, so that it is asked for and can never go out unnoticed. Without a first name a greeting
    /// becomes "Hello," (with the punctuation it had); without a website its " · " goes too.
    /// </summary>
    public static string Fill(string text, MessageValues values)
    {
        if (FirstName(values.PersonName) is null)
        {
            text = Greeting().Replace(text, m => $"{m.Groups["lead"].Value}Hello{m.Groups["end"].Value}");
        }

        if (string.IsNullOrWhiteSpace(values.Website))
        {
            text = WebsiteAfterDot().Replace(text, string.Empty).Replace(WebsiteToken, string.Empty, StringComparison.Ordinal);
        }

        return Placeholder().Replace(text, m => ValueOf(m.Value, values) ?? m.Value);
    }

    /// <summary>Everything a template could ask for that is empty now; the observation is not among them.</summary>
    public static IReadOnlyList<MessagePiece> Empty(MessageValues values) =>
        Needed.Where(n => n.Token != Observation && ValueOf(n.Token, values) is null).Select(n => n.Piece).ToList();

    /// <summary>What a filled-in message still needs, all of it, in a fixed order.</summary>
    public static IReadOnlyList<MessagePiece> Missing(string? subject, string? body, MessageValues values) =>
        Needed.Where(n => ValueOf(n.Token, values) is null && (Has(subject, n.Token) || Has(body, n.Token))).Select(n => n.Piece).ToList();

    /// <summary>The placeholder a piece is written as; null for the postal address, which has none.</summary>
    public static string? TokenOf(MessagePiece piece) => Needed.FirstOrDefault(n => n.Piece == piece).Token;

    /// <summary>How many places the text leaves for the user's own observation.</summary>
    public static int Observations(string? text) => text is null ? 0 : Placeholder().Matches(text).Count(m => m.Value == Observation);

    /// <summary>The first word of a name: "Rod (Rodrick) Pennywhistle" is "Rod". Null when there is none.</summary>
    public static string? FirstName(string? name)
    {
        var word = name?.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim('(', ')', '"', '“', '”', ',', ';');
        return string.IsNullOrEmpty(word) ? null : word;
    }

    private static bool Has(string? text, string token) => text?.Contains(token, StringComparison.Ordinal) == true;

    private static string? ValueOf(string token, MessageValues values)
    {
        var value = token switch
        {
            FirstNameToken => FirstName(values.PersonName),
            "{Company}" => values.Company,
            "{MyName}" => values.MyName,
            "{MyBusiness}" => values.MyBusiness,
            "{WhatWeDo}" => values.WhatWeDo,
            WebsiteToken => values.Website,
            _ => null,
        };
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}

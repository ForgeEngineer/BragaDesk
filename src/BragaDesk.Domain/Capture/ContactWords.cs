using System.Text.RegularExpressions;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Domain.Capture;

/// <param name="First">Who acted first in the text; null when no contact is told.</param>
/// <param name="Only">Set when everything in the text points the same way.</param>
public sealed record ContactEvidence(ActivityDirection? First, ActivityDirection? Only);

/// <summary>
/// Who contacted whom, from the verbs of the text: what I sent, told or delivered is Outbound; what they said, asked, accepted,
/// refused or sent is Inbound. Only what already happened counts: "Follow up with Nora", "send her the quote" are no contact.
/// It corrects the AI when the text is clear; when both sides act, the AI's answer stays.
/// </summary>
public static partial class ContactWords
{
    [GeneratedRegex(@"[\p{L}][\p{L}'’-]*|[.!?;\n]|[,:()]")]
    private static partial Regex Token();

    // Something from them ("a call from Glenn"), in any language of the text.
    [GeneratedRegex(
        @"\b(?:call|e-?mail|message|text|voicemail|letter|note|reply|dm|news) from\b|(?<!never |not |n['’]t )\bheard (?:back )?from\b|\b(?:got|received) (?:an?|his|her|their) (?:call|e-?mail|text|message|reply|voicemail)\b" +
        @"|\b(?:dijo|dice|pidió|preguntó|aceptó|rechazó|llamó|escribió|envió|mandó|contestó|respondió|firmó)(?!\p{L})",
        RegexOptions.IgnoreCase)]
    private static partial Regex FromThem();

    [GeneratedRegex(@"\b(?:hablé|llamé|envié|mandé|escribí|visité|entregué|contesté|respondí|le dije|les dije|me reuní|nos reunimos)(?!\p{L})", RegexOptions.IgnoreCase)]
    private static partial Regex FromMe();

    // Not proof of who acted, nor that it happened already ("meeting with Irene tomorrow"): it only makes the text two-sided.
    [GeneratedRegex(@"\b(?:call|meeting|lunch|coffee|breakfast|dinner|visit|chat|conversation|zoom) with\b", RegexOptions.IgnoreCase)]
    private static partial Regex Together();

    [GeneratedRegex(@"\be-?mail(?:ed|ing|s)?\b|\bcorreo\b", RegexOptions.IgnoreCase)]
    private static partial Regex ByEmail();

    [GeneratedRegex(@"\blinked ?in\b", RegexOptions.IgnoreCase)]
    private static partial Regex ByLinkedIn();

    [GeneratedRegex(@"\b(?:met|visited|in person|stopped by|came by|dropped|lunch|coffee|meeting with|visité|nos reunimos|me reuní)(?!\p{L})", RegexOptions.IgnoreCase)]
    private static partial Regex InPerson();

    [GeneratedRegex(@"\b(?:sent|envié|mandé|envió|mandó)(?!\p{L})", RegexOptions.IgnoreCase)]
    private static partial Regex Sent();

    /// <summary>Said without "I" or "he", these are mine ("Sent Omar the proposal", "called Dana").</summary>
    private static readonly HashSet<string> Mine = Set(
        "sent emailed e-mailed called phoned texted messaged wrote mailed told delivered dropped replied answered responded explained gave showed offered quoted presented " +
        "invoiced visited met talked spoke chatted left returned");

    /// <summary>Said without "I" or "he", these are theirs ("accepted the quote").</summary>
    private static readonly HashSet<string> Theirs = Set("said says accepted refused declined rejected agreed approved signed asks confirmed");

    private static readonly HashSet<string> Skipped = Set(
        "just finally already also again then both really kindly have has had i've we've today yesterday monday tuesday wednesday thursday friday saturday sunday last this week morning afternoon evening night");

    private static readonly HashSet<string> Me = Set("i we i've we've");

    /// <summary>Before a verb, these say nothing about who acted ("to be called", "the invoice that was sent").</summary>
    private static readonly HashSet<string> Unclear = Set(
        "never not to be been was were is are am got get gets if when after before until or as than will would can could should must may might don't didn't hasn't haven't wasn't isn't " +
        "the a an my his her their our your its it me him them us that which for with of in on at by from so");

    private static readonly HashSet<string> Sendable = Set("proposal quote estimate bid invoice email e-mail message text letter contract samples sample price photos voicemail card reply");

    private static readonly HashSet<string> Named = Set("company business shop place guy man woman person someone somebody contact lead"); // "a company called Bluebird"

    private static readonly HashSet<string> AskedMe = Set("me us if for about whether to how what when where why not that");

    public static ContactEvidence Read(string text)
    {
        var from = Verbatim.FromLineAt(text);
        var own = from is { } line ? text[..line] : text; // the verbs of a pasted email are the sender's, not the user's
        var found = Verbs(own)
            .Concat(FromThem().Matches(own).Select(m => (m.Index, Side: ActivityDirection.Inbound)))
            .Concat(FromMe().Matches(own).Select(m => (m.Index, Side: ActivityDirection.Outbound)))
            .OrderBy(f => f.Index).Select(f => f.Side).ToList();
        if (from is not null)
        {
            // Whose email it is, only the AI can tell from the names.
            return new ContactEvidence(found.Count > 0 ? found[0] : ActivityDirection.Inbound, null);
        }

        if (found.Count == 0)
        {
            return new ContactEvidence(null, null);
        }

        var isOneSided = found.All(f => f == found[0]) && !(found[0] == ActivityDirection.Inbound && Together().IsMatch(own));
        return new ContactEvidence(found[0], isOneSided ? found[0] : null);
    }

    /// <summary>The likeliest kind, for a contact the text doesn't say the kind of.</summary>
    public static ActivityType Kind(string text) =>
        ByLinkedIn().IsMatch(text) ? ActivityType.LinkedInMessage
        : ByEmail().IsMatch(text) || Verbatim.FromLineAt(text) is not null ? ActivityType.Email
        : InPerson().IsMatch(text) ? ActivityType.Meeting
        : Sent().IsMatch(text) ? ActivityType.Email
        : ActivityType.Call;

    private static IEnumerable<(int Index, ActivityDirection Side)> Verbs(string text)
    {
        var tokens = Token().Matches(text).Select(m => (m.Index, Word: m.Value.Replace('’', '\'').ToLowerInvariant(), Written: m.Value)).ToList();
        ActivityDirection? last = null;
        for (var i = 0; i < tokens.Count; i++)
        {
            var next = i + 1 < tokens.Count ? tokens[i + 1] : default;
            var following = tokens.Skip(i + 1).Take(3).Select(t => t.Word).ToList();
            if (!IsContact(tokens[i].Word, following))
            {
                continue;
            }

            var before = i - 1;
            while (before >= 0 && Skipped.Contains(tokens[before].Word))
            {
                before--;
            }

            if (before >= 0 && Named.Contains(tokens[before].Word) && tokens[i].Word == "called" && next.Written is { Length: > 0 } name && char.IsUpper(name[0]))
            {
                continue;
            }

            if (SideOf(tokens[i].Word, before < 0 ? string.Empty : tokens[before].Word, following.FirstOrDefault() ?? string.Empty, last) is { } side)
            {
                last = side;
                yield return (tokens[i].Index, side);
            }
        }
    }

    private static bool IsContact(string word, List<string> following) => word switch
    {
        "left" => following.Any(w => w is "message" or "voicemail" or "note" or "vm" or "card" or "samples"), // not "left the job half done"
        "returned" => following.Any(w => w is "call" or "email" or "message" or "text"),
        "went" => following is ["with", ..], // "went with someone else"
        "asked" or "chose" => true,
        _ => Mine.Contains(word) || Theirs.Contains(word),
    };

    private static ActivityDirection? SideOf(string verb, string before, string after, ActivityDirection? last)
    {
        if (Me.Contains(before))
        {
            return verb == "went" ? null : ActivityDirection.Outbound;
        }

        if (before is "" or "." or "!" or "?" or ";" or "\n" or "," or ":" or "(" or ")" or "and" or "but")
        {
            var isTheirs = verb switch
            {
                "asked" or "told" => AskedMe.Contains(after),
                "went" or "chose" => true,
                _ => Theirs.Contains(verb),
            };
            return isTheirs ? ActivityDirection.Inbound : before is "," or "and" or "but" ? last ?? ActivityDirection.Outbound : ActivityDirection.Outbound;
        }

        if (Unclear.Contains(before))
        {
            return null;
        }

        return Sendable.Contains(before) && Mine.Contains(verb) ? ActivityDirection.Outbound : ActivityDirection.Inbound;
    }

    private static HashSet<string> Set(string words) => words.Split(' ').ToHashSet(StringComparer.Ordinal);
}

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Domain.Email;

/// <summary>
/// Whether an answer asks us to stop writing. Look ONLY at the text they wrote (<see cref="SplitText.New"/>): our own footer says
/// "no thanks". Clear means that the whole answer is a no; with anything else in it, the user is asked.
/// </summary>
public static partial class RefusalWords
{
    private const string ANo =
        "no,? thanks?(?: you)?|no,? many thanks|(?:i am |i'?m |we are |we'?re )?not interested|stop|unsubscribe(?: me| us)?|opt[ -]?out"
        + "|(?:remove|delete|take) (?:me|us)(?: off)?(?: (?:from|of))?(?: (?:your|the|this))?(?: (?:mailing|email|contact))?(?: list)?"
        + "|(?:do not|don'?t|stop) (?:email|emailing|contact|contacting|write|writing|message|messaging|send|sending)(?: to)?(?: me| us)?(?: (?:any ?more|again|emails|messages|any more emails))?"
        + "|no,? (?:muchas )?gracias|no (?:me|nos) interesa|no (?:estoy|estamos) interesad[oa]s?"
        + "|(?:dar(?:me|nos)|de(?:me|nos)|da(?:me|nos)|quiero darme)(?: de)? baja|baja"
        + "|(?:quit[ea](?:me|nos)|elimin[ea](?:me|nos)|borr[ea](?:me|nos)|saque(?:me|nos)|saca(?:me|nos))(?: de)?(?: (?:la|su|tu|esta))?(?: lista)?(?: de correos?)?"
        + "|no (?:me|nos) (?:escriban?|escribas|contacten?|contactes|manden?|mandes|envien?|envies)(?: (?:mas|correos|mensajes|mas correos|mas mensajes|de nuevo|otra vez))?";

    private const string Polite = "please|por favor|thanks|thank you|many thanks|gracias|muchas gracias";

    [GeneratedRegex(@"\A(?:(?:hi|hello|hey|hola|dear|" + Polite + @")[ ,]+)*(?:" + ANo + @")(?:[ ,]+(?:" + Polite + @"))*\z")]
    private static partial Regex WholeNo();

    [GeneratedRegex(@"(?<![\w'])(?:no,? thanks?|no,? thank you|not interested|unsubscribe|opt[ -]out|(?:remove|delete|take) (?:me|us) (?:from|off)|remove (?:me|us)|(?:do not|don'?t|stop) (?:email|contact|writ|messag|send)\w*|no,? (?:muchas )?gracias|no (?:me|nos) interesa|no (?:estoy|estamos) interesad\w+|de baja|no (?:me|nos) (?:escrib|contact|mand|envi)\w+|quit[ea](?:me|nos) de)(?![\w'])")]
    private static partial Regex SomeNo();

    // Says nothing: a greeting, thanks for writing, a goodbye.
    [GeneratedRegex(@"\A(?:(?:hi|hello|hey|hola|dear|good (?:morning|afternoon|evening)|buen[oa]s? (?:dias?|tardes?|noches?)|buenas)(?: [\w.'-]+){0,3}|(?:" + Polite + @")(?: (?:so much|again|anyway|for (?:reaching out|writing|your (?:email|message|time|interest|offer))|por (?:escribir|su (?:correo|mensaje|tiempo|interes)|tu (?:correo|mensaje|tiempo))))?|(?:kind |best |warm )?regards|best(?: wishes)?|cheers|sincerely|have a (?:good|great|nice) (?:day|one|week|weekend)|take care|saludos(?: cordiales)?|(?:un )?(?:cordial )?saludo|atentamente|que tenga(?:s)? (?:un )?buen dia|good luck|suerte)\z")]
    private static partial Regex Filler();

    [GeneratedRegex(@"\A(?:sent from|sent via|enviado (?:desde|con)|get outlook for|obtener outlook|obt[eé]n outlook|descargar outlook)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DeviceLine();

    // What makes a "signature" more than one: something is still being said.
    [GeneratedRegex(@"\b(?:but|however|maybe|later|again|call me|write me|email me|text me|contact|next|in (?:a|the|january|february|march|april|may|june|july|august|september|october|november|december)|month|year|week|if|when|how|what|could|can|would|pero|quizas?|tal vez|despues|llam[ae]\w*|luego|proxim\w+|mes|ano|semana|si|cuando|p\.? ?s)\b")]
    private static partial Regex StillTalking();

    [GeneratedRegex(@"[.!?;\n]+")]
    private static partial Regex SentenceEnd();

    /// <param name="ourText">The email they answered: a line of it that some program left unmarked is not theirs.</param>
    /// <param name="names">Who may have signed: the name they write under and the one we know.</param>
    public static Refusal Judge(string newText, string? ourText = null, IEnumerable<string?>? names = null)
    {
        var ours = Lines(ourText).Where(l => l.Length > 3).ToHashSet();
        var lines = Lines(newText).Where(l => !ours.Contains(l)).ToList();
        var end = lines.FindIndex(l => l is "--" or "—" || DeviceLine().IsMatch(l));
        if (end >= 0)
        {
            // Under "--" or "Sent from my iPhone" there is a signature, or nothing.
            var rest = lines.Skip(end + 1).ToList();
            lines = [.. lines.Take(end), .. rest.Any(IsTalk) ? rest : []];
        }

        lines = WithoutSignature(lines, names ?? []);
        var sentences = SentenceEnd().Split(string.Join('\n', lines)).Select(s => s.Trim(' ', ',', ':', '-', '–', '—', '*', '_', '"', '“', '”')).Where(s => s.Any(char.IsLetterOrDigit)).ToList();
        var said = sentences.Where(s => !Filler().IsMatch(s)).ToList();
        if (said.Count > 0 && said.TrueForAll(s => WholeNo().IsMatch(s)))
        {
            return Refusal.Clear;
        }

        return said.Exists(s => SomeNo().IsMatch(s) || WholeNo().IsMatch(s)) ? Refusal.Unclear : Refusal.None;
    }

    // From a line that is only their name (or "Odette Smith, Owner") to the end, when nothing more is said there.
    private static List<string> WithoutSignature(List<string> lines, IEnumerable<string?> names)
    {
        var words = names.SelectMany(n => Normalize(n ?? string.Empty).Split(' ', ',', '.', '(', ')')).Where(w => w.Length > 1).ToHashSet();
        for (var i = 1; i < lines.Count; i++)
        {
            var own = lines[i].Split(' ', ',', '.', '|', '-').Where(w => w.Length > 0).ToList();
            if (own.Count is > 0 and <= 5 && words.Contains(own[0]) && !IsTalk(lines[i]) && !lines.Skip(i + 1).Any(IsTalk))
            {
                return lines[..i];
            }
        }

        return lines;
    }

    private static bool IsTalk(string line) => SomeNo().IsMatch(line) || StillTalking().IsMatch(line);

    private static IEnumerable<string> Lines(string? text) =>
        (text ?? string.Empty).ReplaceLineEndings("\n").Split('\n').Select(Normalize).Where(l => l.Length > 0);

    /// <summary>Lower case, without accents, with one kind of apostrophe and of space.</summary>
    private static string Normalize(string text)
    {
        var plain = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.Format)
            {
                continue;
            }

            plain.Append(c is '’' or '‘' or '´' or '`' ? '\'' : char.IsWhiteSpace(c) ? ' ' : char.ToLowerInvariant(c));
        }

        return string.Join(' ', plain.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}

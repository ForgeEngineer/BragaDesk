using System.Text.RegularExpressions;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Domain.Capture;

/// <summary>What the customer decided, as far as the words of the text show it.</summary>
public static partial class AnswerWords
{
    [GeneratedRegex(
        @"\b(?:not|isn['’]?t|aren['’]?t|can['’]?t|cannot|doesn['’]?t|don['’]?t|won['’]?t)\b[^.,!?\n]{0,40}?\b(?<when>right now|just now|now|at the moment|at this time|for now|this (?:week|month|quarter|year|season|spring|summer|fall|winter))\b" +
        @"|\b(?<when>not (?:ready |just )?yet)|\b(?<when>(?:maybe|try|ask|check|call|talk) (?:me |us |again |back ){0,2}later|another time|some other time|bad time|on hold)\b" +
        @"|\b(?<when>this (?:week|month|quarter|year|season)) is (?:no good|not good|bad|too busy)\b|\b(?:no|declined|passed) (?<when>for now|right now|at the moment)\b" +
        @"|\b(?<when>(?:por )?ahora no|por el momento no|todavia no|mas adelante)\b|\bno\b[^.!?\n]{0,40}?\b(?<when>por ahora|por el momento|ahora)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex NotNowPattern();

    [GeneratedRegex(
        @"\b(?:someone|somebody) else\b|\b(?:went|going|go) with (?:another|a different|a competitor|their|his|her)\b|\b(?:chose|hired?|picked|choosing|hiring|picking) (?:another|a different|someone|somebody|a competitor)\b" +
        @"|\bsaid no\b(?! (?:for|right|at)\b)|\b(?:never|no longer|not ever|cancell?ed|turned (?:us|me|it|this) down)\b|\b(?:declined|rejected|refused)\b(?! (?:for|right|at)\b)|\bnot interested\b(?![^.!?\n]*\bnow\b)" +
        @"|\b(?:dijo que no|eligio a otro|contrato a otro|con otro|ya no|nunca)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex ClearNoPattern();

    [GeneratedRegex(@"\b(?:met|meet|meeting|visit|visited|visiting|lunch|breakfast|dinner|coffee|appointment|walked|walk-?through|stop(?:ped)? by|c[oa]me by|in person|on site|zoom|video call|reunion|reunimos|cita|visite)\b", RegexOptions.IgnoreCase)]
    private static partial Regex MeetingPattern();

    [GeneratedRegex(
        @"\b(?:sent|emailed|mailed|gave|delivered|dropped|submitted|texted|handed|presented)\b[^.!?\n]{0,60}\b(?:proposal|quote|estimate|bid|price)\b|\b(?:proposal|quote|estimate|bid) (?:was |is |has been |already |just )*(?:sent|delivered|out)\b|\bquoted\b" +
        @"|\b(?:envie|mande|entregue)\b[^.!?\n]{0,60}\b(?:propuesta|cotizacion|presupuesto)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex ProposalSentPattern();

    /// <summary>The words that mean "not now" ("right now", "this year"), when the text has no clear no. Not now is not a no.</summary>
    public static string? NotNow(string text)
    {
        var plain = Accents.Remove(text);
        var match = NotNowPattern().Match(plain);
        return match.Success && !ClearNoPattern().IsMatch(plain) ? text.Substring(match.Groups["when"].Index, match.Groups["when"].Length) : null;
    }

    /// <summary>
    /// Whether a NEW deal may start in this stage. Won and Lost are answers to something that already existed, and a meeting or
    /// a sent proposal must be in the text.
    /// </summary>
    public static bool CanStartIn(DealStage stage, string text) => stage switch
    {
        DealStage.New or DealStage.Contacted => true,
        DealStage.Meeting => MeetingPattern().IsMatch(Accents.Remove(text)),
        DealStage.ProposalSent => ProposalSentPattern().IsMatch(Accents.Remove(text)),
        _ => false,
    };
}

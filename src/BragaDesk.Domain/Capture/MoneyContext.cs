using System.Text.RegularExpressions;

namespace BragaDesk.Domain.Capture;

/// <summary>
/// What an amount is for, from the words around it in its own part of the sentence. A deposit, a payment, an invoice, a refund,
/// a discount, a fee or a rate per hour is never the price of the job. The word nearest to the amount decides: "asked for a
/// discount on the $4,800 quote" is a price, "the $2,000 deposit for the job" is not. The text comes without accents.
/// </summary>
internal static partial class MoneyContext
{
    private const int NearBefore = 6;
    private const int NearAfter = 5;

    private const string PartWords =
        @"deposits?|down ?payments?|(?:pre)?payments?|prepaid|(?<!\bto be |\bgets? )paid|install?ments?|retainers?|advances?|up ?front|balance|owe[sd]?|owing|remaining|" +
        @"refund(?:s|ed)?|reimburse(?:d|ment)?|credit(?! card)|discount(?:s|ed)?|rebate|coupon|fees?|surcharge|tip|invoice[sd]?|hourly|rate|" +
        @"anticipo|deposito|enganche|abono|adelanto|cuotas?|pagos?|factura|reembolso|descuento|rebaja|tarifa|comision";

    private const string PriceWords =
        @"prices?|priced|costs?|budget|quot(?:e|es|ed)|estimates?|bid|proposals?|total|worth|value|contract|deal|job|project|spend|pay|" +
        @"precio|presupuesto|cotizacion|costo|cuesta|total|trabajo|proyecto|gastar|pagar";

    [GeneratedRegex(@"\b(?:(?<part>(?:" + PartWords + @")(?![ -]free\b))|(?<price>" + PriceWords + @"))\b", RegexOptions.IgnoreCase)]
    private static partial Regex Kind();

    [GeneratedRegex(@"^\s*(?:off\b|(?:/|per\b|an?\b|each\b|every\b|por\b|la\b|al\b)\s*(?:hour|hr|day|week|month|year|visit|person|unit|foot|sq|square|hora|dia|semana|mes|ano)\b(?! ago)|each\b)", RegexOptions.IgnoreCase)]
    private static partial Regex Rate();

    [GeneratedRegex(@"(?:/|\bper|\ban?|\bpor|\bla)\s*(?:hour|hr|hora)\b", RegexOptions.IgnoreCase)]
    private static partial Regex HourlyAnywhere();

    // Where another thought starts: what comes after "with", "before", "plus"... is not this amount's name.
    [GeneratedRegex(@"[.!?;,:()\n]|\b(?:and|but|so|then|which|with|without|before|after|including|plus|minus|less|once|when|if|until|y|pero|con|sin|mas|menos|antes|despues)\b", RegexOptions.IgnoreCase)]
    private static partial Regex StopAfter();

    [GeneratedRegex(@"[.!?;,:()\n]|\b(?:and|but|so|then|y|pero)\b", RegexOptions.IgnoreCase)]
    private static partial Regex StopBefore();

    // "the deposit, $2,000", "invoice sent: about $900": the amount alone after a comma belongs to what comes before it.
    [GeneratedRegex(@"^\s*(?:(?:about|around|roughly|almost|nearly|close to|maybe|up to|unos|casi|como)\s+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Alone();

    // "after the discount it is $4,500", "with no deposit, $4,500"
    [GeneratedRegex(@"\b(?<never>no|without|sin)\s+(?:[a-z]+\s+)?$|\b(?:after|before|with|including|minus|less|plus|con|despues del?|antes del?)\s+(?:[a-z]+\s+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Aside();

    [GeneratedRegex(@"^\s*(?:(?:of|for|de|por)\s+)?(?:(?:about|around|roughly|almost|nearly|unos|casi)\s+)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Direct();

    [GeneratedRegex(@"^\s*(?:(?:of|is|was|for|de|es|around|about|roughly|almost|nearly|maybe|close to|up to|:)\s*)*$", RegexOptions.IgnoreCase)]
    private static partial Regex Tied();

    [GeneratedRegex(@"[\w'’]+")]
    private static partial Regex Word();

    public static bool HasPartWord(string words) => Kind().Matches(words).Any(m => m.Groups["part"].Success) || HourlyAnywhere().IsMatch(words);

    /// <param name="before">From the amount before this one (or the start) to this one.</param>
    /// <param name="after">From this one to the next (or the end).</param>
    public static bool IsPart(string before, string after)
    {
        if (Rate().IsMatch(after))
        {
            return true;
        }

        var right = StopAfter().Match(after) is { Success: true } stop ? after[..stop.Index] : after;
        var named = Kind().Matches(right).Select(m => (IsPart: m.Groups["part"].Success, Words: Word().Count(right[..m.Index]))).Where(m => m.Words <= NearAfter).ToList();
        var left = Nearest(LeftOf(before, named.Any(n => !n.IsPart)));
        if (named.FirstOrDefault(n => n.IsPart) is { IsPart: true } part)
        {
            return !(left is { IsPart: false, IsTied: true } && part.Words > 2);
        }

        return named is not [{ Words: 0 }, ..] && left is { IsPart: true };
    }

    private static string LeftOf(string before, bool isNamedAfter)
    {
        var stops = StopBefore().Matches(before);
        if (stops.Count == 0)
        {
            return before;
        }

        var start = stops[^1].Index + stops[^1].Length;
        var isAlone = !isNamedAfter && stops[^1].Value is "," or ":" or "(" && Alone().IsMatch(before[start..]);
        return isAlone && !isNamedAfter ? before[(stops.Count > 1 ? stops[^2].Index + stops[^2].Length : 0)..] : before[start..];
    }

    private static (bool IsPart, bool IsTied)? Nearest(string left)
    {
        foreach (var m in Kind().Matches(left).Reverse())
        {
            var gap = left[(m.Index + m.Length)..];
            if (Word().Count(gap) > NearBefore)
            {
                break;
            }

            var isPart = m.Groups["part"].Success;
            var aside = isPart ? Aside().Match(left[..m.Index]) : Match.Empty;
            if (!aside.Success || (!aside.Groups["never"].Success && Direct().IsMatch(gap)))
            {
                return (isPart, Tied().IsMatch(gap));
            }
        }

        return null;
    }
}

using System.Text.RegularExpressions;

namespace BragaDesk.Domain.Email;

/// <summary>What the headers of a message say about it, already decoded. Never logged.</summary>
public sealed record MailHeaders
{
    /// <summary>Without the angle brackets; null when it has none.</summary>
    public string? MessageId { get; init; }

    /// <summary>The messages it answers: In-Reply-To first, then References from the newest to the oldest.</summary>
    public IReadOnlyList<string> Answers { get; init; } = [];

    /// <summary>References as they came, oldest first.</summary>
    public IReadOnlyList<string> References { get; init; } = [];

    public string? FromName { get; init; }

    /// <summary>Lower case; null when it can't be read.</summary>
    public string? FromAddress { get; init; }

    /// <summary>To, then Cc; lower case.</summary>
    public IReadOnlyList<string> To { get; init; } = [];

    public string Subject { get; init; } = string.Empty;

    public string? AutoSubmitted { get; init; }

    public string? Precedence { get; init; }

    /// <summary>One of the older headers that only automatic answers have.</summary>
    public bool HasAutoReplyHeader { get; init; }

    /// <summary>A report from a mail server about a message ("multipart/report; report-type=delivery-status").</summary>
    public bool IsDeliveryReport { get; init; }

    public override string ToString() => nameof(MailHeaders);
}

/// <summary>Out-of-office answers and other mail no person wrote.</summary>
public static partial class AutomaticMail
{
    // For the programs that don't say it in a header. Only at the start: "Re: Out of office next week?" was written by someone.
    [GeneratedRegex(@"\A\s*(?:automatic reply|auto(?:matic)?[- ]?(?:reply|response)|autoreply|out of (?:the )?office|ooo\s*:|respuesta autom[aá]tica|fuera de (?:la )?oficina)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Subject();

    public static bool Is(MailHeaders headers) =>
        (headers.AutoSubmitted is { } auto && !auto.Trim().StartsWith("no", StringComparison.OrdinalIgnoreCase))
        || headers.HasAutoReplyHeader
        || string.Equals(headers.Precedence?.Trim(), "auto_reply", StringComparison.OrdinalIgnoreCase)
        || Subject().IsMatch(headers.Subject);
}

/// <summary>What a mail server reports about one message.</summary>
/// <param name="Action">"failed", "delayed", "delivered"…</param>
/// <param name="Status">"5.1.1"; the first number says whether it is for good.</param>
/// <param name="MessageIds">The message it is about, as far as the report names it.</param>
public sealed record DeliveryReport(string? Action, string? Status, IReadOnlyList<string> MessageIds)
{
    /// <summary>It was given up. "delayed" and 4.x.x mean that the server is still trying, or that it may work another time.</summary>
    public bool IsPermanent =>
        string.Equals(Action?.Trim(), "failed", StringComparison.OrdinalIgnoreCase) && Status?.Trim().StartsWith('5') == true;

    /// <summary>
    /// The address itself is wrong, rather than the mailbox being full (5.2.2) or the message being refused for what it says
    /// (5.3, 5.6, 5.7): then the address does work.
    /// </summary>
    public bool IsWrongAddress
    {
        get
        {
            var status = Status?.Trim() ?? string.Empty;
            return IsPermanent && (status.StartsWith("5.1.", StringComparison.Ordinal) || status.StartsWith("5.4.", StringComparison.Ordinal)
                || status is "5.0.0" or "5.2.1" or "5.5.0");
        }
    }

    public override string ToString() => nameof(DeliveryReport);
}

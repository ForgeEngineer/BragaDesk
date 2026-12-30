using BragaDesk.Domain.Enums;

namespace BragaDesk.Application.Features.Activities;

public sealed record ActivityDto(
    Guid Id,
    ActivityType Type,
    ActivityDirection Direction,
    DateTime OccurredUtc,
    string Summary,
    Guid? CompanyId,
    Guid? PersonId,
    Guid? DealId,
    DateTime CreatedUtc)
{
    /// <summary>Names of the linked records, for display; null when there is no link or it was deleted.</summary>
    public string? CompanyName { get; init; }

    public string? PersonName { get; init; }

    public string? DealTitle { get; init; }

    /// <summary>The email sent from the app that this activity is about; its text is read with it ("Show message").</summary>
    public Guid? EmailId { get; init; }

    /// <summary>The message from the user's own mailbox that this is about ("Show message"); null for anybody else.</summary>
    public Guid? ReplyId { get; init; }

    /// <summary>The subject of a message from the mailbox, or of an answer to one: for display only, never part of the summary.</summary>
    public string? Subject { get; init; }

    /// <summary>An automatic answer, or an email that came back: on the timeline, but not contact.</summary>
    public bool IsNoContact { get; init; }

    /// <summary>"No reply needed": when somebody said so about this message, and who; null when nobody did.</summary>
    public DateTime? NoReplyNeededUtc { get; init; }

    public Guid? NoReplyNeededByUserId { get; init; }

    /// <summary>Written by the spreadsheet import.</summary>
    public bool IsImported { get; init; }

    /// <summary>The user who did it; null for an import, and when it is not known.</summary>
    public Guid? ByUserId { get; init; }
}

/// <summary>
/// List filters (<c>?companyId=…&amp;personId=…&amp;dealId=…&amp;type=1&amp;direction=2&amp;imported=false&amp;fromDate=2026-12-01&amp;toDate=2026-12-31</c>).
/// <see cref="FromDate"/> and <see cref="ToDate"/> are days of the account's calendar, both included. <see cref="From"/>
/// (inclusive) and <see cref="To"/> (exclusive) are instants (UTC; an offset is converted).
/// </summary>
public sealed record ActivityListFilter
{
    public Guid? CompanyId { get; init; }

    public Guid? PersonId { get; init; }

    public Guid? DealId { get; init; }

    public ActivityType? Type { get; init; }

    public ActivityDirection? Direction { get; init; }

    /// <summary>What this user did (<c>?by=…</c>).</summary>
    public Guid? By { get; init; }

    /// <summary>false: without the notes the import wrote; true: only those; absent: everything.</summary>
    public bool? Imported { get; init; }

    public DateOnly? FromDate { get; init; }

    public DateOnly? ToDate { get; init; }

    public DateTime? From { get; init; }

    public DateTime? To { get; init; }
}

/// <summary>Activity lists are always newest first; <see cref="OccurredUtc"/> is the only (and default) sort field.</summary>
public static class ActivitySortFields
{
    public const string OccurredUtc = "occurredUtc";

    public static readonly IReadOnlySet<string> All =
        new HashSet<string>([OccurredUtc], StringComparer.OrdinalIgnoreCase);
}

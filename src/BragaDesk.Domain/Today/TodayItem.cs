using BragaDesk.Domain.Enums;

namespace BragaDesk.Domain.Today;

public enum TodaySubjectKind
{
    Company = 1,
    Person = 2,

    /// <summary>A task linked to nothing.</summary>
    Task = 3,
}

/// <summary>What one item is about.</summary>
public readonly record struct TodaySubject(TodaySubjectKind Kind, Guid Id);

/// <summary>One line on Today: a company, a person without a company, or a task on its own.</summary>
/// <param name="Reasons">Never empty, most important first.</param>
/// <param name="OpenValue">What their open deals are worth, from the values the user entered; null when there are none.</param>
/// <param name="DoNotContact">Only a task the user wrote brings such a record here; nothing may offer to contact them.</param>
public sealed record TodayItem(TodaySubject Subject, string Name, IReadOnlyList<TodayReasonLine> Reasons, decimal? OpenValue, bool DoNotContact)
{
    public TodayReasonLine Top => Reasons[0];
}

/// <param name="Text">A plain sentence: "No reply in 8 days, 2 tries so far".</param>
/// <param name="Brief">The same after a name: "Start with Mike: no reply in 8 days".</param>
/// <param name="Since">The date it is about; the oldest comes first.</param>
/// <param name="Value">The user-entered value of the deal it is about.</param>
/// <param name="ActivityId">The reply it is about.</param>
/// <param name="ReplyRecordedUtc">Only for a reply.</param>
/// <param name="LastMessageId">Only for a reply: the message written down last of all that wait, so what "No reply needed" goes up to.</param>
/// <param name="UserId">In a team: whose task it is, or whom they replied to. Null when it is not known.</param>
public sealed record TodayReasonLine(
    TodayReason Reason,
    string Text,
    string Brief,
    DateOnly Since,
    Guid? PersonId = null,
    Guid? DealId = null,
    string? DealTitle = null,
    decimal? Value = null,
    Guid? TaskId = null,
    DateOnly? TaskDueOn = null,
    bool IsFollowUp = false,
    ActivityType? RepliedBy = null,
    DateTime? ReplyRecordedUtc = null,
    Guid? ActivityId = null,
    Guid? UserId = null,
    Guid? LastMessageId = null);

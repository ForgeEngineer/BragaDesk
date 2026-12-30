using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.People;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Today;

namespace BragaDesk.Application.Features.Today;

/// <summary>The whole Today page.</summary>
/// <param name="Greeting">"Good morning, Sam", by the account's local time.</param>
/// <param name="Headline">"6 things need you today…"; null when nothing does.</param>
/// <param name="Total">Every item, not only the ones in <paramref name="Items"/>.</param>
/// <param name="NewContacts">Null when the account turned the suggestions off.</param>
/// <param name="Week">"This week: 14 touches · 3 replies · $9,200 open · 1 won".</param>
public sealed record TodayDto(
    DateOnly Today,
    string Greeting,
    string? Headline,
    int Total,
    IReadOnlyList<TodayItemDto> Items,
    NewContactsDto? NewContacts,
    string Week)
{
    /// <summary>In a team: "Everybody" instead of "Mine".</summary>
    public bool ShowsEverybody { get; init; }
}

/// <summary>
/// One item, most important first. <see cref="Company"/> is set for a company; <see cref="Person"/> is the person without a
/// company, or the one at the company it is about. A task linked to nothing has neither.
/// </summary>
/// <param name="Name">The company, the person, or the task's title.</param>
/// <param name="Reasons">Never empty; the first one is why it is where it is.</param>
/// <param name="CanContact">False: nothing may offer to contact them.</param>
public sealed record TodayItemDto(
    TodaySubjectKind Kind,
    Guid Id,
    string Name,
    IReadOnlyList<TodayReasonDto> Reasons,
    bool CanContact,
    CompanyDto? Company,
    PersonDto? Person);

/// <param name="Reason">Decides the main action. Never shown as a label.</param>
public sealed record TodayReasonDto(
    TodayReason Reason,
    string Text,
    Guid? DealId,
    Guid? TaskId,
    DateOnly? TaskDueOn,
    ActivityType? RepliedBy)
{
    /// <summary>The email they replied with, when it was read from the user's own mailbox.</summary>
    public Guid? ReplyId { get; init; }

    /// <summary>For a reply: the last message it is about. "No reply needed" covers everything up to it.</summary>
    public Guid? LastMessageId { get; init; }

    /// <summary>The beginning of what they wrote.</summary>
    public string? Excerpt { get; init; }

    /// <summary>In a team: whose task it is, or whom they replied to.</summary>
    public Guid? UserId { get; init; }
}

/// <param name="Daily">The account's number per day.</param>
/// <param name="MadeToday">First contacts already made today.</param>
/// <param name="Remaining">How many more there are to suggest, <paramref name="Companies"/> included.</param>
/// <param name="FocusTags">The tags they were chosen by; empty means everyone.</param>
public sealed record NewContactsDto(
    int Daily, int MadeToday, bool DoneForToday, IReadOnlyList<CompanyDto> Companies, int Remaining, IReadOnlyList<string> FocusTags);

public sealed record TodayCountDto(int Count);

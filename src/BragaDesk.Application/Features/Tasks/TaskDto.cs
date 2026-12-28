namespace BragaDesk.Application.Features.Tasks;

/// <summary>A task. <see cref="DueOn"/> is a date in the account's calendar.</summary>
public sealed record TaskDto(
    Guid Id,
    string Title,
    DateOnly? DueOn,
    DateTime? CompletedUtc,
    bool IsCompleted,
    Guid? CompanyId,
    Guid? PersonId,
    Guid? DealId,
    DateTime CreatedUtc,
    DateTime UpdatedUtc)
{
    /// <summary>Names of the linked company and person, for display; null when there is no link or it was deleted.</summary>
    public string? CompanyName { get; init; }

    public string? PersonName { get; init; }

    /// <summary>Who wrote it, whose it is, and who did it; null when it is not known.</summary>
    public Guid? CreatedByUserId { get; init; }

    public Guid? AssignedToUserId { get; init; }

    public Guid? CompletedByUserId { get; init; }
}

/// <summary>
/// What to do next for a company, person or deal: its earliest open task (undated ones last, then oldest first).
/// </summary>
public sealed record NextStepDto(Guid TaskId, string Title, DateOnly? DueOn);

/// <summary>
/// List filters (<c>?done=false&amp;dueFrom=2026-12-01&amp;dueTo=2026-12-31&amp;overdue=true&amp;companyId=…</c>).
/// <see cref="DueFrom"/>/<see cref="DueTo"/> are inclusive dates. <see cref="Overdue"/> keeps only open tasks due
/// before the account's today (its time zone); due today is not overdue.
/// </summary>
public sealed record TaskListFilter
{
    public bool? Done { get; init; }

    public DateOnly? DueFrom { get; init; }

    public DateOnly? DueTo { get; init; }

    public bool Overdue { get; init; }

    public Guid? CompanyId { get; init; }

    /// <summary>With <see cref="CompanyId"/>: also the tasks of its current people and its deals, as its next step counts them.</summary>
    public bool Related { get; init; }

    public Guid? PersonId { get; init; }

    public Guid? DealId { get; init; }

    /// <summary>Whose they are. Somebody of another account has none here.</summary>
    public Guid? AssignedTo { get; init; }
}

/// <summary>Fields a task list may be sorted by. The default is <see cref="DueOn"/>, tasks without a due date last.</summary>
public static class TaskSortFields
{
    public const string DueOn = "dueOn";
    public const string CreatedUtc = "createdUtc";

    public static readonly IReadOnlySet<string> All =
        new HashSet<string>([DueOn, CreatedUtc], StringComparer.OrdinalIgnoreCase);
}

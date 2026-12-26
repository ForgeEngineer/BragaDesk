using BragaDesk.Domain.Enums;

namespace BragaDesk.Domain.Today;

/// <summary>The account settings the rules depend on.</summary>
public sealed record TodaySettings(string TimeZoneId, int FollowUpCadenceDays, int FollowUpMaxAttempts, int StaleDealDays);

/// <summary>
/// Everything the engine looks at, already read. Only live records of one account. A link to a record that is not here
/// (it was deleted) counts as no link.
/// </summary>
public sealed record TodayFacts(
    IReadOnlyList<CompanyFact> Companies,
    IReadOnlyList<PersonFact> People,
    IReadOnlyList<DealFact> Deals,
    IReadOnlyList<TaskFact> OpenTasks,
    IReadOnlyList<ActivityFact> Activities,
    IReadOnlyList<SnoozeFact> Snoozes);

public sealed record CompanyFact(Guid Id, string Name, RelationshipStatus Status = RelationshipStatus.Lead, bool DoNotContact = false, DateTime? EmailFailedUtc = null);

public sealed record PersonFact(
    Guid Id, string Name, Guid? CompanyId = null, RelationshipStatus Status = RelationshipStatus.Lead, bool DoNotContact = false,
    DateTime? EmailFailedUtc = null);

/// <param name="ChangedUtc">When the deal was added or last changed: working on it is activity too.</param>
/// <param name="FirstStepDone">Won: a task of the deal was finished since. The first step was taken.</param>
public sealed record DealFact(
    Guid Id,
    string Title,
    Guid? CompanyId,
    Guid? PersonId,
    DealStage Stage,
    decimal? Value,
    DateOnly? ExpiresOn,
    DateTime ChangedUtc,
    DateTime? WonUtc = null,
    bool FirstStepDone = false)
{
    public bool IsOpen => Stage is not (DealStage.Won or DealStage.Lost);
}

/// <param name="IsFollowUp">A reminder made by "Remind me to follow up", not a task the user wrote.</param>
public sealed record TaskFact(
    Guid Id,
    string Title,
    DateOnly? DueOn,
    DateTime CreatedUtc,
    Guid? CompanyId = null,
    Guid? PersonId = null,
    Guid? DealId = null,
    bool IsFollowUp = false);

/// <param name="IsNoContact">An automatic answer, or an email that came back.</param>
/// <param name="RecordedUtc">When it was written down, which can be later than when it happened.</param>
public sealed record ActivityFact(
    ActivityType Type,
    ActivityDirection Direction,
    DateTime OccurredUtc,
    DateTime RecordedUtc,
    Guid? CompanyId = null,
    Guid? PersonId = null,
    Guid? DealId = null,
    bool IsImported = false,
    bool IsNoContact = false,
    Guid? Id = null);

public sealed record SnoozeFact(Guid? CompanyId, Guid? PersonId, TodayReason Reason, DateOnly UntilOn, DateTime SnoozedUtc);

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
    IReadOnlyList<SnoozeFact> Snoozes,
    TodayTeam? Team = null);

/// <summary>
/// Who is looking at Today, and with whom they share the account. With fewer than two users nothing depends on who did what.
/// </summary>
/// <param name="ShowsEverybody">False: "Mine", which is what they are in charge of, their tasks, and what has nobody in charge.</param>
public sealed record TodayTeam(Guid UserId, bool ShowsEverybody, IReadOnlyList<UserFact> Users);

/// <param name="IsActive">False: they left the team. Their name still says who did what; nothing waits for them.</param>
public sealed record UserFact(Guid Id, string Name, bool IsActive = true);

/// <param name="DistanceMiles">From where the account starts. Null: not known, or not asked for.</param>
public sealed record CompanyFact(Guid Id, string Name, RelationshipStatus Status = RelationshipStatus.Lead, bool DoNotContact = false, DateTime? EmailFailedUtc = null,
    Guid? InChargeUserId = null, double? DistanceMiles = null);

/// <param name="InChargeUserId">Counts only without a company, like the status.</param>
public sealed record PersonFact(
    Guid Id, string Name, Guid? CompanyId = null, RelationshipStatus Status = RelationshipStatus.Lead, bool DoNotContact = false,
    DateTime? EmailFailedUtc = null, Guid? InChargeUserId = null);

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
/// <param name="AssignedToUserId">Whose task it is; null counts as everybody's.</param>
public sealed record TaskFact(
    Guid Id,
    string Title,
    DateOnly? DueOn,
    DateTime CreatedUtc,
    Guid? CompanyId = null,
    Guid? PersonId = null,
    Guid? DealId = null,
    bool IsFollowUp = false,
    Guid? AssignedToUserId = null);

/// <param name="IsNoContact">An automatic answer, or an email that came back.</param>
/// <param name="RecordedUtc">When it was written down, which can be later than when it happened.</param>
/// <param name="NoReplyNeededUtc">When the user said that this message needs no answer; null: nobody did.</param>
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
    Guid? Id = null,
    Guid? ByUserId = null,
    DateTime? NoReplyNeededUtc = null);

/// <param name="UserId">Whose list it is off; null counts for everybody.</param>
public sealed record SnoozeFact(Guid? CompanyId, Guid? PersonId, TodayReason Reason, DateOnly UntilOn, DateTime SnoozedUtc, Guid? UserId = null);

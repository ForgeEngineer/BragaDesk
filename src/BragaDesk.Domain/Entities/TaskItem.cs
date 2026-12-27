using BragaDesk.Domain.Common;

namespace BragaDesk.Domain.Entities;

/// <summary>
/// Something to do, optionally by a date. Named TaskItem to avoid clashing with <see cref="System.Threading.Tasks.Task"/>.
/// <see cref="DueOn"/> is a calendar date in the account's time zone. Links to a company, person or deal are optional:
/// a personal task ("renew business license") has none.
/// </summary>
public sealed class TaskItem : SoftDeletableEntity, IAccountOwned
{
    public const int TitleMaxLength = FieldLengths.Title;

    private TaskItem()
    {
        Title = string.Empty;
    }

    public Guid AccountId { get; private set; }

    public string Title { get; private set; }

    /// <summary>Due date in the account's local calendar (no time, no zone).</summary>
    public DateOnly? DueOn { get; private set; }

    public DateTime? CompletedUtc { get; private set; }

    public Guid? CompanyId { get; private set; }

    public Guid? PersonId { get; private set; }

    public Guid? DealId { get; private set; }

    /// <summary>
    /// Made by "Remind me to follow up" together with a logged contact, not written by the user. Such a reminder is dropped
    /// from Today, and closed, once the person asked not to be contacted; a task the user wrote stays.
    /// </summary>
    public bool IsFollowUp { get; private set; }

    /// <summary>Who wrote it; null when it is not known.</summary>
    public Guid? CreatedByUserId { get; private set; }

    /// <summary>Whose task it is: whoever made it, until it is given to a teammate. Null counts as everybody's.</summary>
    public Guid? AssignedToUserId { get; private set; }

    /// <summary>Who marked it done; null while it is open, and when it is not known.</summary>
    public Guid? CompletedByUserId { get; private set; }

    public bool IsCompleted => CompletedUtc is not null;

    public static TaskItem Create(
        Guid accountId,
        string title,
        DateOnly? dueOn,
        Guid? companyId = null,
        Guid? personId = null,
        Guid? dealId = null,
        bool isFollowUp = false,
        Guid? byUserId = null)
    {
        return new TaskItem
        {
            AccountId = Guard.NotEmpty(accountId, nameof(AccountId)),
            Title = Guard.Text(title, nameof(Title), TitleMaxLength),
            DueOn = dueOn,
            CompanyId = Guard.OptionalId(companyId, nameof(CompanyId)),
            PersonId = Guard.OptionalId(personId, nameof(PersonId)),
            DealId = Guard.OptionalId(dealId, nameof(DealId)),
            IsFollowUp = isFollowUp,
            CreatedByUserId = Guard.OptionalId(byUserId, nameof(CreatedByUserId)),
            AssignedToUserId = byUserId,
        };
    }

    /// <summary>Gives it to someone on the team. The caller checks that they are a user of this account.</summary>
    public void AssignTo(Guid userId) => AssignedToUserId = Guard.NotEmpty(userId, nameof(AssignedToUserId));

    /// <summary>Nobody's in particular, so everybody's.</summary>
    public void Unassign() => AssignedToUserId = null;

    public void Rename(string title) => Title = Guard.Text(title, nameof(Title), TitleMaxLength);

    /// <summary>Marks the task done. Completing twice keeps the first time, and who did it.</summary>
    public void Complete(DateTime utcNow, Guid? byUserId = null)
    {
        if (IsCompleted)
        {
            return;
        }

        CompletedUtc = Guard.Utc(utcNow, nameof(utcNow));
        CompletedByUserId = Guard.OptionalId(byUserId, nameof(CompletedByUserId));
    }

    public void Reopen() => (CompletedUtc, CompletedByUserId) = (null, null);

    /// <summary>Moves the due date (also used for snooze). Null removes it. A done task must be reopened first.</summary>
    public void Reschedule(DateOnly? dueOn)
    {
        if (IsCompleted)
        {
            throw new DomainException("The task is done; reopen it first.");
        }

        DueOn = dueOn;
    }
}

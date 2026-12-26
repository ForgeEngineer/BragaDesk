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

    public bool IsCompleted => CompletedUtc is not null;

    public static TaskItem Create(
        Guid accountId,
        string title,
        DateOnly? dueOn,
        Guid? companyId = null,
        Guid? personId = null,
        Guid? dealId = null,
        bool isFollowUp = false)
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
        };
    }

    public void Rename(string title) => Title = Guard.Text(title, nameof(Title), TitleMaxLength);

    /// <summary>Marks the task done. Completing twice keeps the first timestamp.</summary>
    public void Complete(DateTime utcNow)
    {
        if (IsCompleted)
        {
            return;
        }

        CompletedUtc = Guard.Utc(utcNow, nameof(utcNow));
    }

    public void Reopen() => CompletedUtc = null;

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

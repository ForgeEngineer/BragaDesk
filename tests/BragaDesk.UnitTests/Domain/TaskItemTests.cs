using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;

namespace BragaDesk.UnitTests.Domain;

public sealed class TaskItemTests
{
    private static readonly Guid AccountId = Guid.CreateVersion7();
    private static readonly Guid PersonId = Guid.CreateVersion7();
    private static readonly DateOnly Friday = new(2026, 12, 18);
    private static readonly DateTime Now = new(2026, 12, 16, 15, 0, 0, DateTimeKind.Utc);

    private static TaskItem NewTask(DateOnly? dueOn = null) => TaskItem.Create(AccountId, "Send quote", dueOn, personId: PersonId);

    [Fact]
    public void Create_sets_fields_and_starts_not_done()
    {
        var task = TaskItem.Create(AccountId, "  Send quote ", Friday, personId: PersonId);

        Assert.Equal("Send quote", task.Title);
        Assert.Equal(Friday, task.DueOn);
        Assert.Equal(PersonId, task.PersonId);
        Assert.False(task.IsCompleted);
        Assert.Null(task.CompletedUtc);
    }

    [Fact]
    public void Due_date_is_optional()
    {
        Assert.Null(NewTask().DueOn);
    }

    [Fact]
    public void Create_allows_a_task_with_no_link()
    {
        var task = TaskItem.Create(AccountId, "Renew business license", Friday);

        Assert.Null(task.CompanyId);
        Assert.Null(task.PersonId);
        Assert.Null(task.DealId);
        Assert.Equal("Renew business license", task.Title);
    }

    [Fact]
    public void Create_accepts_any_single_link()
    {
        Assert.NotNull(TaskItem.Create(AccountId, "x", Friday, companyId: Guid.CreateVersion7()));
        Assert.NotNull(TaskItem.Create(AccountId, "x", Friday, personId: Guid.CreateVersion7()));
        Assert.NotNull(TaskItem.Create(AccountId, "x", Friday, dealId: Guid.CreateVersion7()));
    }

    [Fact]
    public void Create_guards_account_title_and_ids()
    {
        Assert.Throws<DomainException>(() => TaskItem.Create(Guid.Empty, "x", null, personId: PersonId));
        Assert.Throws<DomainException>(() => TaskItem.Create(AccountId, " ", null, personId: PersonId));
        Assert.Throws<DomainException>(() => TaskItem.Create(AccountId, new string('a', TaskItem.TitleMaxLength + 1), null, personId: PersonId));
        Assert.Throws<DomainException>(() => TaskItem.Create(AccountId, "x", null, dealId: Guid.Empty));
    }

    [Fact]
    public void Complete_marks_done_once_and_requires_utc()
    {
        var task = NewTask(Friday);

        Assert.Throws<DomainException>(() => task.Complete(DateTime.SpecifyKind(Now, DateTimeKind.Local)));

        task.Complete(Now);
        task.Complete(Now.AddHours(1));

        Assert.True(task.IsCompleted);
        Assert.Equal(Now, task.CompletedUtc);
    }

    [Fact]
    public void Reopen_clears_the_done_state()
    {
        var task = NewTask(Friday);
        task.Complete(Now);

        task.Reopen();

        Assert.False(task.IsCompleted);
        Assert.Null(task.CompletedUtc);
    }

    [Fact]
    public void Reschedule_moves_or_clears_the_due_date()
    {
        var task = NewTask(Friday);

        task.Reschedule(Friday.AddDays(3));
        Assert.Equal(Friday.AddDays(3), task.DueOn);

        task.Reschedule(null);
        Assert.Null(task.DueOn);
    }

    [Fact]
    public void A_done_task_cannot_be_rescheduled_until_reopened()
    {
        var task = NewTask(Friday);
        task.Complete(Now);

        Assert.Throws<DomainException>(() => task.Reschedule(Friday.AddDays(1)));
        Assert.Equal(Friday, task.DueOn);

        task.Reopen();
        task.Reschedule(Friday.AddDays(1));
        Assert.Equal(Friday.AddDays(1), task.DueOn);
    }

    [Fact]
    public void Rename_trims_and_rejects_blank()
    {
        var task = NewTask();

        task.Rename(" Call back ");
        Assert.Equal("Call back", task.Title);
        Assert.Throws<DomainException>(() => task.Rename(" "));
    }

    [Fact]
    public void MarkDeleted_soft_deletes()
    {
        var task = NewTask();

        task.MarkDeleted(Now);

        Assert.True(task.IsDeleted);
        Assert.Equal(Now, task.DeletedUtc);
    }
}

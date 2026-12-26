using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Tasks;
using BragaDesk.Domain.Entities;

namespace BragaDesk.Application.Interfaces;

/// <summary>Tasks of the current account.</summary>
public interface ITaskRepository
{
    /// <param name="overdueBefore">When set, only open tasks due before this date (the account's today).</param>
    Task<PagedResult<TaskDto>> GetPagedAsync(
        TaskListFilter filter,
        DateOnly? overdueBefore,
        PaginationRequest paging,
        CancellationToken cancellationToken);

    Task<TaskDto?> GetDtoAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The task, tracked for changes; null when not found in the caller's account.</summary>
    Task<TaskItem?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// The open follow-up reminders (not the tasks the user wrote) of a person or, with a company, of the company, its people
    /// and its deals. Tracked.
    /// </summary>
    Task<IReadOnlyList<TaskItem>> GetOpenFollowUpsAsync(Guid? companyId, Guid? personId, CancellationToken cancellationToken);

    void Add(TaskItem task);
}

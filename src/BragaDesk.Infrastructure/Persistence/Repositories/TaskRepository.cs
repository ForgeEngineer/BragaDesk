using System.Linq.Expressions;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Tasks;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

public sealed class TaskRepository(AppDbContext db) : ITaskRepository
{
    public async Task<PagedResult<TaskDto>> GetPagedAsync(
        TaskListFilter filter,
        DateOnly? overdueBefore,
        PaginationRequest paging,
        CancellationToken cancellationToken)
    {
        var query = db.Tasks.AsNoTracking();

        if (paging.Search is { } search)
        {
            var pattern = SearchPattern.Contains(search);
            query = query.Where(t => EF.Functions.ILike(t.Title, pattern, SearchPattern.Escape));
        }

        if (filter.Done is { } done)
        {
            query = done ? query.Where(t => t.CompletedUtc != null) : query.Where(t => t.CompletedUtc == null);
        }

        if (filter.DueFrom is { } dueFrom)
        {
            query = query.Where(t => t.DueOn != null && t.DueOn >= dueFrom);
        }

        if (filter.DueTo is { } dueTo)
        {
            query = query.Where(t => t.DueOn != null && t.DueOn <= dueTo);
        }

        if (overdueBefore is { } today)
        {
            query = query.Where(t => t.CompletedUtc == null && t.DueOn != null && t.DueOn < today);
        }

        if (filter.CompanyId is { } companyId)
        {
            if (filter.Related)
            {
                var people = db.People.Where(p => p.CompanyId == companyId).Select(p => (Guid?)p.Id);
                var deals = db.Deals.Where(d => d.CompanyId == companyId).Select(d => (Guid?)d.Id);
                query = query.Where(t => t.CompanyId == companyId || people.Contains(t.PersonId) || deals.Contains(t.DealId));
            }
            else
            {
                query = query.Where(t => t.CompanyId == companyId);
            }
        }

        if (filter.PersonId is { } personId)
        {
            query = query.Where(t => t.PersonId == personId);
        }

        if (filter.DealId is { } dealId)
        {
            query = query.Where(t => t.DealId == dealId);
        }

        if (filter.AssignedTo is { } userId)
        {
            query = query.Where(t => t.AssignedToUserId == userId);
        }

        var total = await query.CountAsync(cancellationToken);
        if (total == 0)
        {
            return PagedResult<TaskDto>.Empty(paging);
        }

        var items = await Sort(query, paging)
            .Skip(paging.Skip)
            .Take(paging.PageSize)
            .Select(Projection)
            .ToListAsync(cancellationToken);

        return new PagedResult<TaskDto>(await WithNamesAsync(items, cancellationToken), paging.Page, paging.PageSize, total);
    }

    public async Task<TaskDto?> GetDtoAsync(Guid id, CancellationToken cancellationToken)
    {
        var task = await db.Tasks.AsNoTracking().Where(t => t.Id == id).Select(Projection).FirstOrDefaultAsync(cancellationToken);
        return task is null ? null : (await WithNamesAsync([task], cancellationToken))[0];
    }

    public Task<TaskItem?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.Tasks.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

    public async Task<IReadOnlyList<TaskItem>> GetOpenFollowUpsAsync(Guid? companyId, Guid? personId, CancellationToken cancellationToken)
    {
        var open = db.Tasks.Where(t => t.IsFollowUp && t.CompletedUtc == null);
        if (companyId is null)
        {
            return await open.Where(t => t.PersonId != null && t.PersonId == personId).ToListAsync(cancellationToken);
        }

        var people = db.People.Where(p => p.CompanyId == companyId).Select(p => (Guid?)p.Id);
        var deals = db.Deals.Where(d => d.CompanyId == companyId).Select(d => (Guid?)d.Id);
        return await open
            .Where(t => t.CompanyId == companyId || people.Contains(t.PersonId) || deals.Contains(t.DealId))
            .ToListAsync(cancellationToken);
    }

    public void Add(TaskItem task) => db.Tasks.Add(task);

    // Without the names: see WithNamesAsync.
    private static readonly Expression<Func<TaskItem, TaskDto>> Projection = t => new TaskDto(
        t.Id, t.Title, t.DueOn, t.CompletedUtc, t.CompletedUtc != null,
        t.CompanyId, t.PersonId, t.DealId, t.CreatedUtc, t.UpdatedUtc)
    {
        CreatedByUserId = t.CreatedByUserId,
        AssignedToUserId = t.AssignedToUserId,
        CompletedByUserId = t.CompletedByUserId,
    };

    // One more query for the whole page.
    private async Task<List<TaskDto>> WithNamesAsync(List<TaskDto> tasks, CancellationToken ct)
    {
        var names = await RecordNames.LoadAsync(db, tasks.Select(t => t.CompanyId), tasks.Select(t => t.PersonId), [], ct);
        return tasks.ConvertAll(t => t with { CompanyName = names.Of(t.CompanyId), PersonName = names.Of(t.PersonId) });
    }

    // Default: by due date, tasks without one last (in either direction), then oldest first.
    private static IQueryable<TaskItem> Sort(IQueryable<TaskItem> query, PaginationRequest paging)
    {
        var desc = paging.SortDescending;
        return paging.SortBy?.ToLowerInvariant() switch
        {
            "createdutc" => desc
                ? query.OrderByDescending(t => t.CreatedUtc).ThenByDescending(t => t.Id)
                : query.OrderBy(t => t.CreatedUtc).ThenBy(t => t.Id),
            _ => desc
                ? query.OrderBy(t => t.DueOn == null).ThenByDescending(t => t.DueOn).ThenBy(t => t.CreatedUtc).ThenBy(t => t.Id)
                : query.OrderBy(t => t.DueOn == null).ThenBy(t => t.DueOn).ThenBy(t => t.CreatedUtc).ThenBy(t => t.Id),
        };
    }
}

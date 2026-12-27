using BragaDesk.Application.Features.Tasks;
using BragaDesk.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

/// <summary>
/// The next step (earliest open task) of each record on a page, read with ONE query for the whole page.
/// Everything goes through the filtered sets, so deleted tasks, people and deals don't count.
/// </summary>
internal static class NextSteps
{
    /// <summary>Tasks linked to the company itself, to its current people, or to its deals.</summary>
    public static async Task<Dictionary<Guid, NextStepDto>> ForCompaniesAsync(AppDbContext db, CompanyLinks links, CancellationToken ct)
    {
        var (companies, people, deals) = (links.CompanyIds, links.PersonIds, links.DealIds);
        var tasks = await OpenTasks(db)
            .Where(t => (t.CompanyId != null && companies.Contains(t.CompanyId.Value))
                        || (t.PersonId != null && people.Contains(t.PersonId.Value))
                        || (t.DealId != null && deals.Contains(t.DealId.Value)))
            .Select(t => new { t.CompanyId, t.PersonId, t.DealId, t.Id, t.Title, t.DueOn, t.CreatedUtc })
            .ToListAsync(ct);

        return Earliest(tasks.SelectMany(t => links.OwnersOf(t.CompanyId, t.PersonId, t.DealId)
            .Select(owner => new Row { OwnerId = owner, TaskId = t.Id, Title = t.Title, DueOn = t.DueOn, CreatedUtc = t.CreatedUtc })));
    }

    /// <summary>Tasks linked to that person only.</summary>
    public static Task<Dictionary<Guid, NextStepDto>> ForPeopleAsync(AppDbContext db, IReadOnlyList<Guid> ids, CancellationToken ct) =>
        EarliestAsync(
            OpenTasks(db).Where(t => t.PersonId != null && ids.Contains(t.PersonId.Value))
                .Select(t => new Row { OwnerId = t.PersonId!.Value, TaskId = t.Id, Title = t.Title, DueOn = t.DueOn, CreatedUtc = t.CreatedUtc }),
            ids,
            ct);

    /// <summary>
    /// Tasks linked to that deal only, and in the same query the names of the deals' companies and people, by id. See
    /// <see cref="RecordNames"/> for why the names are not looked up inside the paged query.
    /// </summary>
    public static async Task<(Dictionary<Guid, NextStepDto> Steps, Dictionary<Guid, DealWith> Names)> ForDealsWithNamesAsync(
        AppDbContext db, IReadOnlyList<Guid> ids, IReadOnlyList<Guid> companyIds, IReadOnlyList<Guid> personIds, CancellationToken ct)
    {
        if (ids.Count == 0)
        {
            return ([], []);
        }

        var rows = await OpenTasks(db).Where(t => t.DealId != null && ids.Contains(t.DealId.Value))
            .Select(t => new { IsName = false, OwnerId = t.DealId!.Value, TaskId = t.Id, t.Title, t.DueOn, t.CreatedUtc, InCharge = (Guid?)null })
            .Concat(db.Companies.Where(c => companyIds.Contains(c.Id))
                .Select(c => new { IsName = true, OwnerId = c.Id, TaskId = c.Id, Title = c.Name, DueOn = (DateOnly?)null, c.CreatedUtc, InCharge = c.InChargeUserId }))
            .Concat(db.People.Where(p => personIds.Contains(p.Id))
                .Select(p => new
                {
                    IsName = true, OwnerId = p.Id, TaskId = p.Id, Title = p.Name, DueOn = (DateOnly?)null, p.CreatedUtc,
                    InCharge = p.CompanyId == null ? p.InChargeUserId : db.Companies.Where(c => c.Id == p.CompanyId).Select(c => c.InChargeUserId).FirstOrDefault(),
                }))
            .ToListAsync(ct);

        return (
            Earliest(rows.Where(r => !r.IsName)
                .Select(r => new Row { OwnerId = r.OwnerId, TaskId = r.TaskId, Title = r.Title, DueOn = r.DueOn, CreatedUtc = r.CreatedUtc })),
            rows.Where(r => r.IsName).ToDictionary(r => r.OwnerId, r => new DealWith(r.Title, r.InCharge)));
    }

    private static IQueryable<TaskItem> OpenTasks(AppDbContext db) =>
        db.Tasks.AsNoTracking().Where(t => t.CompletedUtc == null);

    private static async Task<Dictionary<Guid, NextStepDto>> EarliestAsync(IQueryable<Row> rows, IReadOnlyList<Guid> ids, CancellationToken ct) =>
        ids.Count == 0 ? [] : Earliest(await rows.ToListAsync(ct));

    // A page has at most 100 owners, so their open tasks are few enough to pick the earliest of here.
    // Same order as the task list: due date, undated last, then oldest first.
    private static Dictionary<Guid, NextStepDto> Earliest(IEnumerable<Row> rows) =>
        rows.GroupBy(r => r.OwnerId)
            .ToDictionary(
                g => g.Key,
                g => g.OrderBy(r => r.DueOn ?? DateOnly.MaxValue)
                    .ThenBy(r => r.DueOn is null)
                    .ThenBy(r => r.CreatedUtc)
                    .ThenBy(r => r.TaskId)
                    .Select(r => new NextStepDto(r.TaskId, r.Title, r.DueOn))
                    .First());

    private sealed class Row
    {
        public Guid OwnerId { get; init; }

        public Guid TaskId { get; init; }

        public required string Title { get; init; }

        public DateOnly? DueOn { get; init; }

        public DateTime CreatedUtc { get; init; }
    }
}

/// <summary>Whom a deal is with, and who is in charge of them.</summary>
internal sealed record DealWith(string Name, Guid? InChargeUserId);

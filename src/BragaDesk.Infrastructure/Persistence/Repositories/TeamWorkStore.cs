using BragaDesk.Application.Features.Team;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

/// <summary>
/// The Team page. Each table is read once for everybody and put together in memory: no query per person, and no join
/// PostgreSQL could get wrong without statistics. Users are outside the tenant filter, so the account is named by hand.
/// </summary>
public sealed class TeamWorkStore(AppDbContext db, ITenantContext tenant) : ITeamWorkStore
{
    private sealed record Row(Guid Id, ActivityType Type, ActivityDirection Direction, DateTime OccurredUtc, Guid ByUserId, Guid? CompanyId, Guid? PersonId, Guid? DealId);

    public async Task<TeamWorkDto> GetAsync(DateTime sinceUtc, DateTime nowUtc, DateOnly today, CancellationToken cancellationToken)
    {
        var people = await db.Users.AsNoTracking()
            .Where(u => tenant.AccountId != null && u.AccountId == tenant.AccountId && u.DeactivatedUtc == null)
            .OrderBy(u => u.Name).ThenBy(u => u.Id)
            .Select(u => new
            {
                u.Id, u.Name,
                Role = db.UserRoles.Any(r => r.UserId == u.Id && r.RoleId == RoleConfiguration.OwnerRoleId) ? UserRoles.Owner : UserRoles.Member,
            })
            .ToListAsync(cancellationToken);

        // Real things somebody here had a part in: no import notes, no automatic answers, no email that came back.
        var happened = db.Activities.AsNoTracking()
            .Where(a => a.ByUserId != null && !a.IsImported && !a.IsNoContact && a.OccurredUtc <= nowUtc);

        // What they did themselves. Of a call or an email from a customer they only took the answer; in a meeting both were there.
        var did = happened.Where(a => a.Direction != ActivityDirection.Inbound || a.Type == ActivityType.Meeting);

        var kinds = await did.GroupBy(a => new { By = a.ByUserId!.Value, a.Type })
            .Select(g => new { g.Key.By, g.Key.Type, Count = g.Count(a => a.OccurredUtc >= sinceUtc), LastUtc = g.Max(a => a.OccurredUtc) })
            .ToListAsync(cancellationToken);
        var counts = kinds.ToDictionary(k => (k.By, k.Type), k => k.Count);
        var lastUtc = kinds.GroupBy(k => k.By).ToDictionary(g => g.Key, g => g.Max(k => k.LastUtc));

        var moments = lastUtc.Values.Distinct().ToList();
        var last = (await Rows(did.Where(a => moments.Contains(a.OccurredUtc))).ToListAsync(cancellationToken))
            .Where(r => lastUtc.GetValueOrDefault(r.ByUserId) == r.OccurredUtc)
            .GroupBy(r => r.ByUserId)
            .ToDictionary(g => g.Key, g => g.MaxBy(r => r.Id)!);
        var latest = await Rows(happened.OrderByDescending(a => a.OccurredUtc).ThenByDescending(a => a.Id).Take(TeamWork.Latest)).ToListAsync(cancellationToken);
        var things = await NameAsync([.. last.Values, .. latest], cancellationToken);

        var customers = await db.Companies.Where(c => c.InChargeUserId != null).Select(c => c.InChargeUserId!.Value)
            .Concat(db.People.Where(p => p.InChargeUserId != null && p.CompanyId == null).Select(p => p.InChargeUserId!.Value))
            .GroupBy(id => id).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        var tasks = await db.Tasks.Where(t => t.AssignedToUserId != null && t.CompletedUtc == null).GroupBy(t => t.AssignedToUserId!.Value)
            .Select(g => new { g.Key, Open = g.Count(), Overdue = g.Count(t => t.DueOn != null && t.DueOn < today) })
            .ToDictionaryAsync(g => g.Key, cancellationToken);

        int Count(Guid user, ActivityType type) => counts.GetValueOrDefault((user, type));
        return new TeamWorkDto(
            TeamWork.Days,
            people.OrderBy(p => p.Id != tenant.UserId).Select(p => new TeamMemberWorkDto(
                p.Id, p.Name, p.Role, Count(p.Id, ActivityType.Call), Count(p.Id, ActivityType.Email), Count(p.Id, ActivityType.Meeting),
                Count(p.Id, ActivityType.Note), Count(p.Id, ActivityType.LinkedInMessage),
                last.TryGetValue(p.Id, out var row) ? things[row.Id] : null,
                customers.GetValueOrDefault(p.Id), tasks.GetValueOrDefault(p.Id)?.Open ?? 0, tasks.GetValueOrDefault(p.Id)?.Overdue ?? 0)).ToList(),
            latest.ConvertAll(r => things[r.Id]));
    }

    private static IQueryable<Row> Rows(IQueryable<Activity> activities) =>
        activities.Select(a => new Row(a.Id, a.Type, a.Direction, a.OccurredUtc, a.ByUserId!.Value, a.CompanyId, a.PersonId, a.DealId));

    // Who it was with. Something logged only on a deal was with the deal's company or person.
    private async Task<Dictionary<Guid, TeamThingDto>> NameAsync(List<Row> rows, CancellationToken ct)
    {
        var dealIds = rows.Where(r => r.CompanyId is null && r.PersonId is null).Select(r => r.DealId).OfType<Guid>().Distinct().ToList();
        var deals = dealIds.Count == 0
            ? []
            : await db.Deals.Where(d => dealIds.Contains(d.Id)).Select(d => new { d.Id, d.CompanyId, d.PersonId }).ToDictionaryAsync(d => d.Id, ct);
        rows = rows.DistinctBy(r => r.Id).Select(r => r.DealId is { } id && deals.TryGetValue(id, out var deal)
            ? r with { CompanyId = deal.CompanyId, PersonId = deal.PersonId } : r).ToList();
        var names = await RecordNames.LoadAsync(db, rows.Select(r => r.CompanyId), rows.Select(r => r.PersonId), [], ct);
        return rows.ToDictionary(r => r.Id, r =>
        {
            var company = names.Of(r.CompanyId);
            var person = company is null ? names.Of(r.PersonId) : null;
            return new TeamThingDto(
                r.Id, r.Type, r.Direction, r.OccurredUtc, r.ByUserId, company ?? person,
                company is null ? null : r.CompanyId, person is null ? null : r.PersonId);
        });
    }
}

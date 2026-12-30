using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Places;
using BragaDesk.Domain.Today;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

/// <summary>
/// The facts for the Today engine: six queries, whatever the account holds, with only the columns the rules look at.
/// Everything goes through the filtered sets, so other accounts' and deleted records never reach the engine.
/// </summary>
public sealed class TodayRepository(AppDbContext db, IPlaces places) : ITodayRepository
{
    public async Task<TodayFacts> GetFactsAsync(GeoPoint? start, CancellationToken cancellationToken)
    {
        var companies = await CompaniesAsync(start, cancellationToken);
        var people = await db.People.AsNoTracking()
            .Select(p => new PersonFact(p.Id, p.Name, p.CompanyId, p.Status, p.DoNotContact, p.EmailFailedUtc, p.InChargeUserId))
            .ToListAsync(cancellationToken);
        var deals = await db.Deals.AsNoTracking()
            .Where(d => d.Stage != DealStage.Lost)
            .Select(d => new DealFact(
                d.Id, d.Title, d.CompanyId, d.PersonId, d.Stage, d.Value, d.ExpiresOn, d.UpdatedUtc, d.WonUtc,
                d.WonUtc != null && db.Tasks.Any(t => t.DealId == d.Id && t.CompletedUtc >= d.WonUtc)))
            .ToListAsync(cancellationToken);
        var tasks = await db.Tasks.AsNoTracking()
            .Where(t => t.CompletedUtc == null)
            .Select(t => new TaskFact(t.Id, t.Title, t.DueOn, t.CreatedUtc, t.CompanyId, t.PersonId, t.DealId, t.IsFollowUp, t.AssignedToUserId))
            .ToListAsync(cancellationToken);
        var activities = await db.Activities.AsNoTracking()
            .Select(a => new ActivityFact(a.Type, a.Direction, a.OccurredUtc, a.CreatedUtc, a.CompanyId, a.PersonId, a.DealId, a.IsImported, a.IsNoContact, a.Id, a.ByUserId, a.NoReplyNeededUtc))
            .ToListAsync(cancellationToken);
        var snoozes = await db.Snoozes.AsNoTracking()
            .Select(s => new SnoozeFact(s.CompanyId, s.PersonId, s.Reason, s.UntilOn, s.SnoozedUtc, s.UserId))
            .ToListAsync(cancellationToken);

        return new TodayFacts(companies, people, deals, tasks, activities, snoozes);
    }

    private async Task<List<CompanyFact>> CompaniesAsync(GeoPoint? start, CancellationToken ct)
    {
        if (start is not { } from)
        {
            return await db.Companies.AsNoTracking()
                .Select(c => new CompanyFact(c.Id, c.Name, c.Status, c.DoNotContact, c.EmailFailedUtc, c.InChargeUserId, null))
                .ToListAsync(ct);
        }

        var found = await db.Companies.AsNoTracking()
            .Select(c => new
            {
                Fact = new CompanyFact(c.Id, c.Name, c.Status, c.DoNotContact, c.EmailFailedUtc, c.InChargeUserId, null),
                c.ZipCode, c.City, c.State,
            })
            .ToListAsync(ct);
        return found.ConvertAll(c => c.Fact with { DistanceMiles = places.Find(c.ZipCode, c.City, c.State)?.MilesTo(from) });
    }

    public async Task<NewContactPicks> PickNewContactsAsync(
        IReadOnlyList<Guid> candidates, IReadOnlyList<string> focusTags, int take, CancellationToken cancellationToken)
    {
        var query = (focusTags.Count > 0 ? TagSql.CompaniesWithAnyTag(db, focusTags) : db.Companies).AsNoTracking()
            .Where(c => candidates.Contains(c.Id));

        var remaining = focusTags.Count > 0 ? await query.CountAsync(cancellationToken) : candidates.Count;
        var ids = remaining == 0 || take == 0
            ? []
            : await query.BestContactFirst(db).ThenBy(c => c.Name).ThenBy(c => c.Id).Select(c => c.Id).Take(take).ToListAsync(cancellationToken);
        return new NewContactPicks(ids, remaining);
    }

    public async Task<IReadOnlyList<Snooze>> GetSnoozesAsync(Guid? companyId, Guid? personId, Guid userId, CancellationToken cancellationToken) =>
        await db.Snoozes
            .Where(s => s.CompanyId == companyId && s.PersonId == personId && (s.UserId == userId || s.UserId == null))
            .ToListAsync(cancellationToken);

    public void Add(Snooze snooze) => db.Snoozes.Add(snooze);
}

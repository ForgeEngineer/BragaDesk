using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Features.Capture;
using BragaDesk.Application.Features.Deals;
using BragaDesk.Application.Features.Deals.Queries;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

public sealed class DealRepository(AppDbContext db, ITenantContext tenant) : IDealRepository
{
    public async Task<IReadOnlyList<CaptureOpenDeal>> GetOpenOfAsync(Guid? companyId, Guid? personId, CancellationToken cancellationToken) =>
        await db.Deals.AsNoTracking()
            .Where(d => d.Stage != DealStage.Won && d.Stage != DealStage.Lost)
            .Where(d => (companyId != null && d.CompanyId == companyId) || (personId != null && d.PersonId == personId))
            .OrderByDescending(d => d.UpdatedUtc).ThenBy(d => d.Id)
            .Take(25)
            .Select(d => new CaptureOpenDeal(d.Id, d.Title, d.Stage, d.Value, d.ExpiresOn))
            .ToListAsync(cancellationToken);

    public async Task<PagedResult<DealDto>> GetPagedAsync(
        DealListFilter filter,
        PaginationRequest paging,
        CancellationToken cancellationToken)
    {
        var query = db.Deals.AsNoTracking();

        if (paging.Search is { } search)
        {
            var pattern = SearchPattern.Contains(search);
            query = query.Where(d => EF.Functions.ILike(d.Title, pattern, SearchPattern.Escape));
        }

        if (filter.Stage is { } stage)
        {
            query = query.Where(d => d.Stage == stage);
        }

        if (filter.Open is { } open)
        {
            query = open
                ? query.Where(d => d.Stage != DealStage.Won && d.Stage != DealStage.Lost)
                : query.Where(d => d.Stage == DealStage.Won || d.Stage == DealStage.Lost);
        }

        if (filter.CompanyId is { } companyId)
        {
            query = query.Where(d => d.CompanyId == companyId);
        }

        if (filter.PersonId is { } personId)
        {
            query = query.Where(d => d.PersonId == personId);
        }

        if (InChargeChoice.From(filter.InCharge, tenant.UserId) is { } inCharge)
        {
            query = query.InChargeIs(db, inCharge.UserId);
        }

        if (filter.HasNextStep is { } hasNextStep)
        {
            query = query.Where(d => db.Tasks.Any(t => t.DealId == d.Id && t.CompletedUtc == null) == hasNextStep);
        }

        var total = await query.CountAsync(cancellationToken);
        if (total == 0)
        {
            return PagedResult<DealDto>.Empty(paging);
        }

        var items = await Project(Sort(query, paging).Skip(paging.Skip).Take(paging.PageSize))
            .ToListAsync(cancellationToken);

        return new PagedResult<DealDto>(await WithNamesAndNextStepAsync(items, cancellationToken), paging.Page, paging.PageSize, total);
    }

    // One query for all counts and totals, one per column for its cards, one for every card's names and next step: the number never
    // depends on how many deals there are.
    public async Task<IReadOnlyList<DealBoardColumn>> GetBoardAsync(
        IReadOnlyList<DealStage> stages, DateTime wonSinceUtc, string? inCharge, PaginationRequest paging, CancellationToken cancellationToken)
    {
        var onBoard = db.Deals.AsNoTracking()
            .Where(d => stages.Contains(d.Stage) && (d.Stage != DealStage.Won || d.WonUtc >= wonSinceUtc));
        if (InChargeChoice.From(inCharge, tenant.UserId) is { } choice)
        {
            onBoard = onBoard.InChargeIs(db, choice.UserId);
        }

        var totals = await onBoard
            .GroupBy(d => d.Stage)
            .Select(g => new { Stage = g.Key, Count = g.Count(), Total = g.Sum(d => d.Value) ?? 0m, WithValue = g.Count(d => d.Value != null) })
            .ToDictionaryAsync(x => x.Stage, cancellationToken);

        var cards = new List<DealDto>();
        foreach (var stage in stages.Where(totals.ContainsKey))
        {
            var column = onBoard.Where(d => d.Stage == stage);
            var sorted = stage == DealStage.Won
                ? column.OrderByDescending(d => d.WonUtc)
                : column.OrderBy(d => d.ExpiresOn == null).ThenBy(d => d.ExpiresOn).ThenByDescending(d => d.UpdatedUtc);
            cards.AddRange(await Project(sorted.ThenByDescending(d => d.Id).Skip(paging.Skip).Take(paging.PageSize)).ToListAsync(cancellationToken));
        }

        var byStage = (await WithNamesAndNextStepAsync(cards, cancellationToken)).ToLookup(d => d.Stage);
        return stages.Select(stage =>
        {
            var total = totals.GetValueOrDefault(stage);
            var count = total?.Count ?? 0;
            return new DealBoardColumn(
                stage, count, total?.Total ?? 0m, count - (total?.WithValue ?? 0), byStage[stage].ToList(), count > (long)paging.Skip + paging.PageSize);
        }).ToList();
    }

    public async Task<DealDto?> GetDtoAsync(Guid id, CancellationToken cancellationToken)
    {
        var deal = await Project(db.Deals.AsNoTracking().Where(d => d.Id == id)).FirstOrDefaultAsync(cancellationToken);
        return deal is null ? null : (await WithNamesAndNextStepAsync([deal], cancellationToken))[0];
    }

    public Task<Deal?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.Deals.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

    public void Add(Deal deal) => db.Deals.Add(deal);

    // One more query for the whole page.
    private async Task<List<DealDto>> WithNamesAndNextStepAsync(List<DealDto> deals, CancellationToken ct)
    {
        var (steps, names) = await NextSteps.ForDealsWithNamesAsync(
            db,
            deals.ConvertAll(d => d.Id),
            deals.Select(d => d.CompanyId).OfType<Guid>().Distinct().ToList(),
            deals.Select(d => d.PersonId).OfType<Guid>().Distinct().ToList(),
            ct);
        return deals.ConvertAll(d => d with
        {
            CompanyName = d.CompanyId is { } company ? names.GetValueOrDefault(company)?.Name : null,
            PersonName = d.PersonId is { } person ? names.GetValueOrDefault(person)?.Name : null,
            InChargeUserId = (d.CompanyId ?? d.PersonId) is { } followed ? names.GetValueOrDefault(followed)?.InChargeUserId : null,
            NextStep = steps.GetValueOrDefault(d.Id),
        });
    }

    // Without the names: see WithNamesAndNextStepAsync.
    private static IQueryable<DealDto> Project(IQueryable<Deal> deals) =>
        deals.Select(d => new DealDto(
            d.Id,
            d.Title,
            d.CompanyId,
            null,
            d.PersonId,
            null,
            d.Stage,
            d.Stage != DealStage.Won && d.Stage != DealStage.Lost,
            d.Value,
            d.ExpiresOn,
            d.ExpectedCloseOn,
            d.ProposalUrl,
            d.WonUtc,
            d.LostUtc,
            d.LostReason,
            d.CreatedUtc,
            d.UpdatedUtc));

    // Without sortBy: most recently updated first. Deals without an expiry/value sort last either way.
    private static IQueryable<Deal> Sort(IQueryable<Deal> query, PaginationRequest paging)
    {
        var desc = paging.SortDescending;
        return paging.SortBy?.ToLowerInvariant() switch
        {
            "updatedutc" => desc
                ? query.OrderByDescending(d => d.UpdatedUtc).ThenByDescending(d => d.Id)
                : query.OrderBy(d => d.UpdatedUtc).ThenBy(d => d.Id),
            "expireson" => desc
                ? query.OrderBy(d => d.ExpiresOn == null).ThenByDescending(d => d.ExpiresOn).ThenByDescending(d => d.Id)
                : query.OrderBy(d => d.ExpiresOn == null).ThenBy(d => d.ExpiresOn).ThenBy(d => d.Id),
            "value" => desc
                ? query.OrderBy(d => d.Value == null).ThenByDescending(d => d.Value).ThenByDescending(d => d.Id)
                : query.OrderBy(d => d.Value == null).ThenBy(d => d.Value).ThenBy(d => d.Id),
            _ => query.OrderByDescending(d => d.UpdatedUtc).ThenByDescending(d => d.Id),
        };
    }
}

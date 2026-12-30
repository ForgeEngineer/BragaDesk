using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Tags;
using BragaDesk.Application.Common.Time;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Places;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

/// <summary>Account scoping and soft-delete hiding come from the global query filters, never a hand-written WHERE.</summary>
public sealed class CompanyRepository(AppDbContext db, ITenantContext tenant, IPlaces places) : ICompanyRepository
{
    public async Task<PagedResult<CompanyDto>> GetPagedAsync(
        CompanyListFilter filter,
        PaginationRequest paging,
        CancellationToken cancellationToken)
    {
        var query = await InFilterViewAsync(Filtered(filter, paging.Search), filter, cancellationToken);
        if (string.Equals(paging.SortBy, CompanySortFields.Nearest, StringComparison.OrdinalIgnoreCase)
            && await Distances.StartAsync(db, tenant, places, cancellationToken) is { } start)
        {
            return await NearestAsync(query, start, paging, cancellationToken);
        }

        var total = await query.CountAsync(cancellationToken);
        if (total == 0)
        {
            return PagedResult<CompanyDto>.Empty(paging);
        }

        var items = await Sort(query, paging)
            .Skip(paging.Skip)
            .Take(paging.PageSize)
            .Select(CompanyMappings.Projection)
            .ToListAsync(cancellationToken);

        return new PagedResult<CompanyDto>(
            await WithContactAndNextStepAsync(items, cancellationToken), paging.Page, paging.PageSize, total);
    }

    // PostgreSQL doesn't know where places are, so the whole list is put in order here: a few short columns of each company.
    private async Task<PagedResult<CompanyDto>> NearestAsync(IQueryable<Company> query, GeoPoint start, PaginationRequest paging, CancellationToken ct)
    {
        var all = (await query.OrderBy(c => c.Name).ThenBy(c => c.Id).Select(c => new { c.Id, c.ZipCode, c.City, c.State }).ToListAsync(ct))
            .ConvertAll(c => (c.Id, Miles: places.Find(c.ZipCode, c.City, c.State)?.MilesTo(start)));

        // OrderBy keeps equal ones as they came: by name.
        var page = all.OrderBy(c => c.Miles ?? double.MaxValue).Skip(paging.Skip).Take(paging.PageSize).Select(c => c.Id).ToList();
        var byId = await GetDtosAsync(page, ct);
        return new PagedResult<CompanyDto>(page.Select(id => byId.GetValueOrDefault(id)).OfType<CompanyDto>().ToList(), paging.Page, paging.PageSize, all.Count)
        {
            WithoutDistance = all.Count(c => c.Miles is null),
        };
    }

    public async Task<CompanyViewCounts> GetViewCountsAsync(CompanyListFilter filter, string? search, CancellationToken cancellationToken)
    {
        var query = await InPlaceFilterAsync(Filtered(filter, search), filter, cancellationToken);
        var sets = await db.LoadViewSetsAsync(view: null, cancellationToken);
        return new CompanyViewCounts(
            await query.CountAsync(cancellationToken),
            await query.InView(CompanyView.NeverContacted, sets).CountAsync(cancellationToken),
            await query.InView(CompanyView.WaitingOnReply, sets).CountAsync(cancellationToken),
            await query.InView(CompanyView.ActiveDeal, sets).CountAsync(cancellationToken),
            await query.InView(CompanyView.Customers, sets).CountAsync(cancellationToken));
    }

    public async Task<IReadOnlyList<TagCount>> GetTagCountsAsync(CompanyListFilter filter, string? search, CancellationToken cancellationToken) =>
        await TagCounts.CountAsync(
            (await InFilterViewAsync(Filtered(filter, search), filter, cancellationToken)).GroupBy(c => c.Tags), cancellationToken);

    private async Task<IQueryable<Company>> InFilterViewAsync(IQueryable<Company> companies, CompanyListFilter filter, CancellationToken ct)
    {
        companies = await InPlaceFilterAsync(companies, filter, ct);
        return filter.View is { } view ? companies.InView(view, await db.LoadViewSetsAsync(view, ct)) : companies;
    }

    private async Task<IQueryable<Company>> InPlaceFilterAsync(IQueryable<Company> companies, CompanyListFilter filter, CancellationToken ct)
    {
        if (filter.WithoutPlace is not { } without)
        {
            return companies;
        }

        var ids = (await Distances.OfCompaniesAsync(db, places, ct)).Where(c => c.Value is null == without).Select(c => c.Key).ToList();
        return companies.Where(c => ids.Contains(c.Id));
    }

    // Every filter except the view and the place, shared by the list, the view counts and the tag counts.
    private IQueryable<Company> Filtered(CompanyListFilter filter, string? searchText)
    {
        var query = (TagSql.Normalize(filter.Tag) is { Count: > 0 } tags ? TagSql.CompaniesWithTags(db, tags) : db.Companies).AsNoTracking();

        if (!string.IsNullOrWhiteSpace(searchText))
        {
            var search = searchText.Trim();
            var pattern = SearchPattern.Contains(search);
            query = query.Where(c => EF.Functions.ILike(c.Name, pattern, SearchPattern.Escape)
                                     || (c.Website != null && EF.Functions.ILike(c.Website, pattern, SearchPattern.Escape))
                                     || (c.City != null && EF.Functions.ILike(c.City, pattern, SearchPattern.Escape)));
        }

        if (filter.Status is { } status)
        {
            query = query.Where(c => c.Status == status);
        }

        if (filter.Source is { } source)
        {
            query = query.Where(c => c.Source == source);
        }

        if (filter.DoNotContact is { } doNotContact)
        {
            query = query.Where(c => c.DoNotContact == doNotContact);
        }

        if (InChargeChoice.From(filter.InCharge, tenant.UserId) is { } inCharge)
        {
            query = query.InChargeIs(inCharge.UserId);
        }

        if (filter.Reachable is { } reachable)
        {
            query = query.Reachable(db, reachable);
        }

        if (UtcInstant.From(filter.ImportedFrom) is { } importedFrom)
        {
            query = query.Where(c => c.Source == Source.Import && c.CreatedUtc >= importedFrom);
        }

        if (UtcInstant.From(filter.ImportedTo) is { } importedTo)
        {
            query = query.Where(c => c.Source == Source.Import && c.CreatedUtc <= importedTo);
        }

        return query;
    }

    public async Task<CompanyDto?> GetDtoAsync(Guid id, CancellationToken cancellationToken)
    {
        var company = await db.Companies.AsNoTracking()
            .Where(c => c.Id == id)
            .Select(CompanyMappings.Projection)
            .FirstOrDefaultAsync(cancellationToken);

        return company is null ? null : (await WithContactAndNextStepAsync([company], cancellationToken))[0];
    }

    public async Task<IReadOnlyDictionary<Guid, CompanyDto>> GetDtosAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, CompanyDto>();
        }

        var companies = await db.Companies.AsNoTracking()
            .Where(c => ids.Contains(c.Id))
            .Select(CompanyMappings.Projection)
            .ToListAsync(cancellationToken);
        return (await WithContactAndNextStepAsync(companies, cancellationToken)).ToDictionary(c => c.Id);
    }

    public async Task<int?> GetDistanceAsync(Company company, CancellationToken cancellationToken) =>
        Distances.Shown(
            await Distances.StartAsync(db, tenant, places, cancellationToken), places.Find(company.ZipCode, company.City, company.State));

    public async Task<CompanyDetailsDto?> GetDetailsAsync(Guid id, CancellationToken cancellationToken)
    {
        var company = await GetDtoAsync(id, cancellationToken);
        return company is null ? null : new CompanyDetailsDto(company, await GetCountsAsync(id, cancellationToken));
    }

    public Task<Company?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.Companies.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) =>
        db.Companies.AnyAsync(c => c.Id == id, cancellationToken);

    public async Task<CompanyCounts> GetCountsAsync(Guid id, CancellationToken cancellationToken)
    {
        var people = await db.People.CountAsync(p => p.CompanyId == id, cancellationToken);
        var openDeals = await db.Deals.CountAsync(
            d => d.CompanyId == id && d.Stage != DealStage.Won && d.Stage != DealStage.Lost, cancellationToken);
        var openTasks = await db.Tasks.CountAsync(t => t.CompanyId == id && t.CompletedUtc == null, cancellationToken);
        return new CompanyCounts(people, openDeals, openTasks);
    }

    public async Task ReplacePrimaryContactAsync(Guid companyId, Person person, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Writes the row unchanged only to lock it, so two replacements for one company run one after the other.
        await db.Companies.Where(c => c.Id == companyId)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.UpdatedUtc, c => c.UpdatedUtc), cancellationToken);

        // Two saves on purpose: the unique index is checked per statement, so the old one is cleared first.
        var current = await db.People
            .Where(p => p.CompanyId == companyId && p.IsPrimaryContact && p.Id != person.Id)
            .ToListAsync(cancellationToken);
        current.ForEach(p => p.ClearPrimaryContact());
        await db.SaveChangesAsync(cancellationToken);

        person.MakePrimaryContact();
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public void Add(Company company) => db.Companies.Add(company);

    // Four more queries for the whole page, however many companies it has.
    private async Task<List<CompanyDto>> WithContactAndNextStepAsync(List<CompanyDto> companies, CancellationToken ct)
    {
        var ids = companies.ConvertAll(c => c.Id);
        var links = await CompanyLinks.LoadAsync(db, ids, ct);
        var steps = await NextSteps.ForCompaniesAsync(db, links, ct);
        var active = await db.WithContactOrOpenDealAsync(links, ct);

        var start = await Distances.StartAsync(db, tenant, places, ct);

        return companies.ConvertAll(c => c with
        {
            DistanceMiles = start is null ? null : Distances.Shown(start, places.Find(c.ZipCode, c.City, c.State)),
            PrimaryContact = links.PrimaryContacts.GetValueOrDefault(c.Id),
            NextStep = steps.GetValueOrDefault(c.Id),
            NeedsNextStep = !steps.ContainsKey(c.Id) && active.Contains(c.Id),
        });
    }

    // Id is the tie-breaker so paging is stable when values repeat.
    private IQueryable<Company> Sort(IQueryable<Company> query, PaginationRequest paging)
    {
        var desc = paging.SortDescending;
        return paging.SortBy?.ToLowerInvariant() switch
        {
            "bestcontact" => query.BestContactFirst(db).ThenBy(c => c.Name).ThenBy(c => c.Id),
            "createdutc" => desc
                ? query.OrderByDescending(c => c.CreatedUtc).ThenByDescending(c => c.Id)
                : query.OrderBy(c => c.CreatedUtc).ThenBy(c => c.Id),
            "updatedutc" => desc
                ? query.OrderByDescending(c => c.UpdatedUtc).ThenByDescending(c => c.Id)
                : query.OrderBy(c => c.UpdatedUtc).ThenBy(c => c.Id),
            _ => desc
                ? query.OrderByDescending(c => c.Name).ThenByDescending(c => c.Id)
                : query.OrderBy(c => c.Name).ThenBy(c => c.Id),
        };
    }
}

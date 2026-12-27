using System.Linq.Expressions;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Tags;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Features.People;
using BragaDesk.Application.Features.Tasks;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

/// <summary>
/// People with their company (left join; the company side is tenant- and soft-delete-filtered too). The effective
/// status and Do Not Contact are computed in SQL with the same rules as <see cref="Person.EffectiveStatus"/> and
/// <see cref="Person.IsEffectivelyDoNotContact"/>, so filters and paging run in the database.
/// </summary>
public sealed class PersonRepository(AppDbContext db, ITenantContext tenant) : IPersonRepository
{
    public async Task<PagedResult<PersonDto>> GetPagedAsync(
        PersonListFilter filter,
        PaginationRequest paging,
        CancellationToken cancellationToken)
    {
        var people = Filtered(filter, paging.Search);
        var total = await people.CountAsync(cancellationToken);
        if (total == 0)
        {
            return PagedResult<PersonDto>.Empty(paging);
        }

        // The page first, then its companies.
        var items = await WithCompany(Sort(people, paging).Skip(paging.Skip).Take(paging.PageSize))
            .Select(ToDto)
            .ToListAsync(cancellationToken);

        return new PagedResult<PersonDto>(await WithNextStepAsync(items, cancellationToken), paging.Page, paging.PageSize, total);
    }

    public Task<IReadOnlyList<TagCount>> GetTagCountsAsync(PersonListFilter filter, string? search, CancellationToken cancellationToken) =>
        TagCounts.CountAsync(Filtered(filter, search).GroupBy(p => p.Tags), cancellationToken);

    // Every filter, shared by the list and the tag counts. What depends on the company is asked as "is it in this set of
    // companies", which PostgreSQL works out once. Joining the companies to every person took it 300 to 450 ms on tables
    // without statistics.
    private IQueryable<Person> Filtered(PersonListFilter filter, string? searchText)
    {
        var people = (TagSql.Normalize(filter.Tag) is { Count: > 0 } tags ? TagSql.PeopleWithTags(db, tags) : db.People).AsNoTracking();

        if (!string.IsNullOrWhiteSpace(searchText))
        {
            var pattern = SearchPattern.Contains(searchText.Trim());
            var named = db.Companies.Where(c => EF.Functions.ILike(c.Name, pattern, SearchPattern.Escape)).Select(c => c.Id);
            people = people.Where(p => EF.Functions.ILike(p.Name, pattern, SearchPattern.Escape)
                                       || (p.Email != null && EF.Functions.ILike(p.Email, pattern, SearchPattern.Escape))
                                       || (p.Phone != null && EF.Functions.ILike(p.Phone, pattern, SearchPattern.Escape))
                                       || (p.CompanyId != null && named.Contains(p.CompanyId.Value)));
        }

        if (filter.CompanyId is { } companyId)
        {
            people = people.Where(p => p.CompanyId == companyId);
        }

        if (filter.Source is { } source)
        {
            people = people.Where(p => p.Source == source);
        }

        if (filter.Status is { } status)
        {
            // The company's status; the person's own only without a (non-deleted) company.
            var all = db.Companies.Select(c => c.Id);
            var withStatus = db.Companies.Where(c => c.Status == status).Select(c => c.Id);
            people = people.Where(p => (p.CompanyId != null && withStatus.Contains(p.CompanyId.Value))
                                       || (p.Status == status && (p.CompanyId == null || !all.Contains(p.CompanyId.Value))));
        }

        if (InChargeChoice.From(filter.InCharge, tenant.UserId) is { } inCharge)
        {
            people = people.InChargeIs(db, inCharge.UserId);
        }

        if (filter.DoNotContact is { } doNotContact)
        {
            var optedOut = db.Companies.Where(c => c.DoNotContact).Select(c => c.Id);
            people = doNotContact
                ? people.Where(p => p.DoNotContact || (p.CompanyId != null && optedOut.Contains(p.CompanyId.Value)))
                : people.Where(p => !p.DoNotContact && (p.CompanyId == null || !optedOut.Contains(p.CompanyId.Value)));
        }

        return people;
    }

    private IQueryable<Row> WithCompany(IQueryable<Person> people) =>
        from p in people
        join c in db.Companies.AsNoTracking() on p.CompanyId equals (Guid?)c.Id into linked
        from c in linked.DefaultIfEmpty()
        select new Row { Person = p, Company = c };

    public Task<Person?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.People.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken) =>
        db.People.AnyAsync(p => p.Id == id, cancellationToken);

    public Task<int> CountOpenDealsAsync(Guid personId, CancellationToken cancellationToken) =>
        db.Deals.CountAsync(
            d => d.PersonId == personId && d.Stage != DealStage.Won && d.Stage != DealStage.Lost, cancellationToken);

    public async Task<NextStepDto?> GetNextStepAsync(Guid personId, CancellationToken cancellationToken) =>
        (await NextSteps.ForPeopleAsync(db, [personId], cancellationToken)).GetValueOrDefault(personId);

    public Task<bool> HasContactOrOpenDealAsync(Guid personId, CancellationToken cancellationToken) =>
        db.PeopleWithContactOrOpenDeal([personId]).AnyAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, PersonDto>> GetDtosAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return new Dictionary<Guid, PersonDto>();
        }

        var people = await WithCompany(db.People.AsNoTracking().Where(p => ids.Contains(p.Id)))
            .Select(ToDto)
            .ToListAsync(cancellationToken);
        return (await WithNextStepAsync(people, cancellationToken)).ToDictionary(p => p.Id);
    }

    public void Add(Person person) => db.People.Add(person);

    // Two more queries for the whole page, however many people it has.
    private async Task<List<PersonDto>> WithNextStepAsync(List<PersonDto> people, CancellationToken ct)
    {
        var ids = people.ConvertAll(p => p.Id);
        var steps = await NextSteps.ForPeopleAsync(db, ids, ct);
        var active = await db.PeopleWithContactOrOpenDeal(ids).ToHashSetAsync(ct);
        return people.ConvertAll(p => p with
        {
            NextStep = steps.GetValueOrDefault(p.Id),
            NeedsNextStep = !steps.ContainsKey(p.Id) && active.Contains(p.Id),
        });
    }

    private static readonly Expression<Func<Row, PersonDto>> ToDto = r => new PersonDto(
            r.Person.Id,
            r.Person.Name,
            r.Person.Title,
            r.Person.Email,
            r.Person.Phone,
            r.Person.LinkedInUrl,
            r.Person.CompanyId,
            r.Company == null ? null : r.Company.Name,
            r.Person.IsPrimaryContact,
            r.Person.Status,
            r.Company == null ? r.Person.Status : r.Company.Status,
            r.Person.Source,
            r.Person.DoNotContact,
            r.Person.DoNotContact || (r.Company != null && r.Company.DoNotContact),
            r.Person.Tags,
            r.Person.CreatedUtc,
            r.Person.UpdatedUtc)
    {
        EmailFails = r.Person.EmailFailedUtc != null,
        InChargeUserId = r.Company == null ? r.Person.InChargeUserId : r.Company.InChargeUserId,
    };

    private static IQueryable<Person> Sort(IQueryable<Person> people, PaginationRequest paging)
    {
        var desc = paging.SortDescending;
        return paging.SortBy?.ToLowerInvariant() switch
        {
            "createdutc" => desc
                ? people.OrderByDescending(p => p.CreatedUtc).ThenByDescending(p => p.Id)
                : people.OrderBy(p => p.CreatedUtc).ThenBy(p => p.Id),
            "updatedutc" => desc
                ? people.OrderByDescending(p => p.UpdatedUtc).ThenByDescending(p => p.Id)
                : people.OrderBy(p => p.UpdatedUtc).ThenBy(p => p.Id),
            _ => desc
                ? people.OrderByDescending(p => p.Name).ThenByDescending(p => p.Id)
                : people.OrderBy(p => p.Name).ThenBy(p => p.Id),
        };
    }

    // Member-init (not a constructor) so EF can translate member access on it in later operators.
    private sealed class Row
    {
        public required Person Person { get; init; }

        public Company? Company { get; init; }
    }
}

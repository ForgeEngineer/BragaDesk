using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Tags;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Domain.Entities;

namespace BragaDesk.Application.Interfaces;

/// <summary>
/// Companies of the current account. Scoping and soft-delete hiding come from the persistence layer's query
/// filters, so an id from another account (or a deleted one) is simply not found.
/// </summary>
public interface ICompanyRepository
{
    Task<PagedResult<CompanyDto>> GetPagedAsync(CompanyListFilter filter, PaginationRequest paging, CancellationToken cancellationToken);

    /// <summary>How many companies each preset view holds under the same filters and search (the filter's own view is ignored).</summary>
    Task<CompanyViewCounts> GetViewCountsAsync(CompanyListFilter filter, string? search, CancellationToken cancellationToken);

    /// <summary>Every tag on the companies matching the filters (view included) and search, with how many have it, most used first.</summary>
    Task<IReadOnlyList<TagCount>> GetTagCountsAsync(CompanyListFilter filter, string? search, CancellationToken cancellationToken);

    Task<CompanyDto?> GetDtoAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>These companies, by id. Ids that are not found are left out.</summary>
    Task<IReadOnlyDictionary<Guid, CompanyDto>> GetDtosAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken);

    /// <summary>How far this company is, in whole miles; null when that isn't known.</summary>
    Task<int?> GetDistanceAsync(Company company, CancellationToken cancellationToken);

    Task<CompanyDetailsDto?> GetDetailsAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The company, tracked for changes; null when not found in the caller's account.</summary>
    Task<Company?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Ownership check for an id the client sent.</summary>
    Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken);

    Task<CompanyCounts> GetCountsAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Makes <paramref name="person"/> (tracked, a member of the company) its primary contact in place of the current
    /// one, in one transaction. Saves.
    /// </summary>
    Task ReplacePrimaryContactAsync(Guid companyId, Person person, CancellationToken cancellationToken);

    void Add(Company company);
}

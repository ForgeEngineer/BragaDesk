using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using MediatR;

namespace BragaDesk.Application.Features.Companies.Queries.GetCompanies;

/// <summary>
/// Reference slice: a paged list of the caller's companies. Search matches name, website and city;
/// filters are status, source, tag, doNotContact, reachable and the preset view.
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetCompaniesQuery(PaginationRequest Paging, CompanyListFilter? Filter = null)
    : IRequest<Result<PagedResult<CompanyDto>>>, IPagedQuery, ICompanyFilterQuery;

public sealed class GetCompaniesQueryValidator : PagedQueryValidator<GetCompaniesQuery>
{
    public GetCompaniesQueryValidator()
        : base(CompanySortFields.All)
    {
        this.AddFilterRules();
    }
}

public sealed class GetCompaniesQueryHandler(ICompanyRepository companies)
    : IRequestHandler<GetCompaniesQuery, Result<PagedResult<CompanyDto>>>
{
    public async Task<Result<PagedResult<CompanyDto>>> Handle(GetCompaniesQuery request, CancellationToken cancellationToken) =>
        await companies.GetPagedAsync(request.Filter ?? new CompanyListFilter(), request.Paging, cancellationToken);
}

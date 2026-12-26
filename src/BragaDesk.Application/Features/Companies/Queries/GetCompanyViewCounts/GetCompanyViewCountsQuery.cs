using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Companies.Queries.GetCompanyViewCounts;

/// <summary>How many companies each preset view holds, under the same search and filters as the list.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetCompanyViewCountsQuery(string? Search, CompanyListFilter? Filter = null)
    : IRequest<Result<CompanyViewCounts>>, ICompanyFilterQuery;

public sealed class GetCompanyViewCountsQueryValidator : AbstractValidator<GetCompanyViewCountsQuery>
{
    public GetCompanyViewCountsQueryValidator()
    {
        RuleFor(q => q.Search).MaximumLength(PaginationRequest.MaxSearchLength);
        this.AddFilterRules();
    }
}

public sealed class GetCompanyViewCountsQueryHandler(ICompanyRepository companies)
    : IRequestHandler<GetCompanyViewCountsQuery, Result<CompanyViewCounts>>
{
    public async Task<Result<CompanyViewCounts>> Handle(GetCompanyViewCountsQuery request, CancellationToken cancellationToken) =>
        await companies.GetViewCountsAsync(request.Filter ?? new CompanyListFilter(), request.Search, cancellationToken);
}

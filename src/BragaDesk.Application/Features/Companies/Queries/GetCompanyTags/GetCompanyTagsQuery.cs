using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Tags;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Companies.Queries.GetCompanyTags;

/// <summary>
/// Every tag on the companies that match the same search and filters as the list (tags already chosen and the view
/// included), with its count, most used first. So a count is how many companies are left after choosing that tag too.
/// Not paged: it fills one filter list.
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetCompanyTagsQuery(string? Search = null, CompanyListFilter? Filter = null)
    : IRequest<Result<IReadOnlyList<TagCount>>>, ICompanyFilterQuery;

public sealed class GetCompanyTagsQueryValidator : AbstractValidator<GetCompanyTagsQuery>
{
    public GetCompanyTagsQueryValidator()
    {
        RuleFor(q => q.Search).MaximumLength(PaginationRequest.MaxSearchLength);
        this.AddFilterRules();
    }
}

public sealed class GetCompanyTagsQueryHandler(ICompanyRepository companies)
    : IRequestHandler<GetCompanyTagsQuery, Result<IReadOnlyList<TagCount>>>
{
    public async Task<Result<IReadOnlyList<TagCount>>> Handle(GetCompanyTagsQuery request, CancellationToken cancellationToken) =>
        Result<IReadOnlyList<TagCount>>.Success(await companies.GetTagCountsAsync(request.Filter ?? new CompanyListFilter(), request.Search, cancellationToken));
}

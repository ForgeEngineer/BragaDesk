using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Companies.Queries.GetCompanyTimeline;

/// <summary>
/// Everything that happened with a company: activities linked to the company itself, to any of its (current,
/// non-deleted) people, or to any of its deals. Newest first, paged.
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetCompanyTimelineQuery(Guid CompanyId, PaginationRequest Paging)
    : IRequest<Result<PagedResult<ActivityDto>>>, IPagedQuery;

public sealed class GetCompanyTimelineQueryValidator : PagedQueryValidator<GetCompanyTimelineQuery>
{
    public GetCompanyTimelineQueryValidator()
        : base(ActivitySortFields.All)
    {
    }
}

public sealed class GetCompanyTimelineQueryHandler(ICompanyRepository companies, IActivityRepository activities)
    : IRequestHandler<GetCompanyTimelineQuery, Result<PagedResult<ActivityDto>>>
{
    public async Task<Result<PagedResult<ActivityDto>>> Handle(GetCompanyTimelineQuery request, CancellationToken cancellationToken)
    {
        if (!await companies.ExistsAsync(request.CompanyId, cancellationToken))
        {
            return CrmErrors.CompanyNotFound;
        }

        return await activities.GetCompanyTimelineAsync(request.CompanyId, request.Paging, cancellationToken);
    }
}

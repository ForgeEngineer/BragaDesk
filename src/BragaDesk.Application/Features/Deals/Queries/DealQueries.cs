using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Deals.Queries;

/// <summary>Paged deals. Search matches the title.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetDealsQuery(PaginationRequest Paging, DealListFilter? Filter = null)
    : IRequest<Result<PagedResult<DealDto>>>, IPagedQuery;

public sealed class GetDealsQueryValidator : PagedQueryValidator<GetDealsQuery>
{
    public GetDealsQueryValidator()
        : base(DealSortFields.All)
    {
        RuleFor(q => q.Filter!.Stage).IsInEnum().When(q => q.Filter?.Stage is not null).OverridePropertyName("stage");
        RuleFor(q => q.Filter!.InCharge).Must(InChargeChoice.IsValid).When(q => q.Filter is not null).WithMessage(InChargeChoice.Message).OverridePropertyName("inCharge");
    }
}

public sealed class GetDealsQueryHandler(IDealRepository deals)
    : IRequestHandler<GetDealsQuery, Result<PagedResult<DealDto>>>
{
    public async Task<Result<PagedResult<DealDto>>> Handle(GetDealsQuery request, CancellationToken cancellationToken) =>
        await deals.GetPagedAsync(request.Filter ?? new DealListFilter(), request.Paging, cancellationToken);
}

[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetDealByIdQuery(Guid Id) : IRequest<Result<DealDto>>;

public sealed class GetDealByIdQueryHandler(IDealRepository deals) : IRequestHandler<GetDealByIdQuery, Result<DealDto>>
{
    public async Task<Result<DealDto>> Handle(GetDealByIdQuery request, CancellationToken cancellationToken) =>
        await deals.GetDtoAsync(request.Id, cancellationToken) is { } dto ? dto : CrmErrors.DealNotFound;
}

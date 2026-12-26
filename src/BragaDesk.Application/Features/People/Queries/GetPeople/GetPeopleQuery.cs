using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.People.Queries.GetPeople;

/// <summary>Paged people. Search matches name, email, phone and company name.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetPeopleQuery(PaginationRequest Paging, PersonListFilter? Filter = null)
    : IRequest<Result<PagedResult<PersonDto>>>, IPagedQuery, IPersonFilterQuery;

public sealed class GetPeopleQueryValidator : PagedQueryValidator<GetPeopleQuery>
{
    public GetPeopleQueryValidator()
        : base(PersonSortFields.All)
    {
        this.AddFilterRules();
    }
}

public sealed class GetPeopleQueryHandler(IPersonRepository people)
    : IRequestHandler<GetPeopleQuery, Result<PagedResult<PersonDto>>>
{
    public async Task<Result<PagedResult<PersonDto>>> Handle(GetPeopleQuery request, CancellationToken cancellationToken) =>
        await people.GetPagedAsync(request.Filter ?? new PersonListFilter(), request.Paging, cancellationToken);
}

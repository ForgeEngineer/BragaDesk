using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using MediatR;

namespace BragaDesk.Application.Features.People.Queries.GetPersonById;

/// <summary>One person with their company name, next step and effective status / Do Not Contact.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetPersonByIdQuery(Guid Id) : IRequest<Result<PersonDto>>;

public sealed class GetPersonByIdQueryHandler(IPersonRepository people, ICompanyRepository companies)
    : IRequestHandler<GetPersonByIdQuery, Result<PersonDto>>
{
    public async Task<Result<PersonDto>> Handle(GetPersonByIdQuery request, CancellationToken cancellationToken) =>
        await people.GetAsync(request.Id, cancellationToken) is { } person
            ? await person.ToDtoAsync(people, companies, cancellationToken)
            : CrmErrors.PersonNotFound;
}

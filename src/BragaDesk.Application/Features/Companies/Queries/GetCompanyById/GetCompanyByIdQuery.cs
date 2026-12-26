using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using MediatR;

namespace BragaDesk.Application.Features.Companies.Queries.GetCompanyById;

/// <summary>One company with its counts of people, open deals and open tasks. Another account's id is a 404.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetCompanyByIdQuery(Guid Id) : IRequest<Result<CompanyDetailsDto>>;

public sealed class GetCompanyByIdQueryHandler(ICompanyRepository companies)
    : IRequestHandler<GetCompanyByIdQuery, Result<CompanyDetailsDto>>
{
    public async Task<Result<CompanyDetailsDto>> Handle(GetCompanyByIdQuery request, CancellationToken cancellationToken) =>
        await companies.GetDetailsAsync(request.Id, cancellationToken) is { } details
            ? details
            : CrmErrors.CompanyNotFound;
}

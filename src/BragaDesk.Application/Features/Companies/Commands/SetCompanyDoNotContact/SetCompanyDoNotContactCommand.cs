using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using MediatR;

namespace BragaDesk.Application.Features.Companies.Commands.SetCompanyDoNotContact;

/// <summary>Do Not Contact on a company also covers all its people.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record SetCompanyDoNotContactCommand(Guid Id, bool DoNotContact) : IRequest<Result<CompanyDto>>, IMutatingCommand;

public sealed class SetCompanyDoNotContactCommandHandler(ICompanyRepository companies, IUnitOfWork uow)
    : IRequestHandler<SetCompanyDoNotContactCommand, Result<CompanyDto>>
{
    public async Task<Result<CompanyDto>> Handle(SetCompanyDoNotContactCommand request, CancellationToken cancellationToken)
    {
        if (await companies.GetAsync(request.Id, cancellationToken) is not { } company)
        {
            return CrmErrors.CompanyNotFound;
        }

        company.SetDoNotContact(request.DoNotContact);
        await uow.SaveChangesAsync(cancellationToken);
        return (await companies.GetDtoAsync(company.Id, cancellationToken))!;
    }
}

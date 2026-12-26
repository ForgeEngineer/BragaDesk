using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Companies.Commands.SetPrimaryContact;

/// <summary>
/// Makes a person the company's primary contact, replacing the current one. The person must already belong to the
/// company: 422 <c>person_not_in_company</c> otherwise, 404 for another account's (or a deleted) person or company.
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record SetPrimaryContactCommand(Guid Id, Guid PersonId) : IRequest<Result<CompanyDto>>, IMutatingCommand;

public sealed class SetPrimaryContactCommandValidator : AbstractValidator<SetPrimaryContactCommand>
{
    public SetPrimaryContactCommandValidator() => RuleFor(c => c.PersonId).NotEmpty();
}

public sealed class SetPrimaryContactCommandHandler(ICompanyRepository companies, IPersonRepository people)
    : IRequestHandler<SetPrimaryContactCommand, Result<CompanyDto>>
{
    public async Task<Result<CompanyDto>> Handle(SetPrimaryContactCommand request, CancellationToken cancellationToken)
    {
        if (!await companies.ExistsAsync(request.Id, cancellationToken))
        {
            return CrmErrors.CompanyNotFound;
        }

        if (await people.GetAsync(request.PersonId, cancellationToken) is not { } person)
        {
            return CrmErrors.PersonNotFound;
        }

        if (person.CompanyId != request.Id)
        {
            return Error.Rule(
                ErrorCodes.PersonNotInCompany,
                "This person doesn't belong to the company. Move them to it first.");
        }

        await companies.ReplacePrimaryContactAsync(request.Id, person, cancellationToken);
        return (await companies.GetDtoAsync(request.Id, cancellationToken))!;
    }
}

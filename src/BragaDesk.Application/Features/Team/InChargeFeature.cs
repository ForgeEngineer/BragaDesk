using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.People;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Team;

/// <summary>Puts a user of the account in charge of a company, or nobody (<see cref="UserId"/> null). Anyone on the team may.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record PutInChargeOfCompanyCommand(Guid Id, Guid? UserId) : IRequest<Result<CompanyDto>>, IMutatingCommand;

/// <summary>The same for a person without a company; with one it is 422 <c>in_charge_from_company</c>.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record PutInChargeOfPersonCommand(Guid Id, Guid? UserId) : IRequest<Result<PersonDto>>, IMutatingCommand;

public sealed class PutInChargeOfCompanyCommandValidator : AbstractValidator<PutInChargeOfCompanyCommand>
{
    public PutInChargeOfCompanyCommandValidator() => RuleFor(c => c.UserId).OptionalId();
}

public sealed class PutInChargeOfPersonCommandValidator : AbstractValidator<PutInChargeOfPersonCommand>
{
    public PutInChargeOfPersonCommandValidator() => RuleFor(c => c.UserId).OptionalId();
}

public sealed class InChargeHandlers(ICompanyRepository companies, IPersonRepository people, ITeamStore team, IUnitOfWork uow) :
    IRequestHandler<PutInChargeOfCompanyCommand, Result<CompanyDto>>,
    IRequestHandler<PutInChargeOfPersonCommand, Result<PersonDto>>
{
    public async Task<Result<CompanyDto>> Handle(PutInChargeOfCompanyCommand request, CancellationToken cancellationToken)
    {
        if (await companies.GetAsync(request.Id, cancellationToken) is not { } company)
        {
            return CrmErrors.CompanyNotFound;
        }

        if (request.UserId is { } userId && !await team.IsMemberAsync(userId, cancellationToken))
        {
            return CrmErrors.UserNotFound;
        }

        company.PutInCharge(request.UserId);
        await uow.SaveChangesAsync(cancellationToken);
        return (await companies.GetDtoAsync(company.Id, cancellationToken))!;
    }

    public async Task<Result<PersonDto>> Handle(PutInChargeOfPersonCommand request, CancellationToken cancellationToken)
    {
        if (await people.GetAsync(request.Id, cancellationToken) is not { } person)
        {
            return CrmErrors.PersonNotFound;
        }

        if (request.UserId is { } userId && !await team.IsMemberAsync(userId, cancellationToken))
        {
            return CrmErrors.UserNotFound;
        }

        if (person.CompanyId is not null)
        {
            return Error.Rule(
                ErrorCodes.InChargeFromCompany,
                "This person has a company, so whoever is in charge of the company is in charge of them. Change it there.");
        }

        person.PutInCharge(request.UserId);
        await uow.SaveChangesAsync(cancellationToken);
        return await person.ToDtoAsync(people, companies, cancellationToken);
    }
}

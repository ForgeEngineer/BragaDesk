using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Companies.Commands.UpdateCompany;

/// <summary>Replaces the name and contact details. Blank optional values clear the field.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record UpdateCompanyCommand(
    Guid Id,
    string? Name,
    string? Website,
    string? Phone,
    string? Email,
    string? Industry,
    string? City,
    string? State,
    Source Source,
    string? ZipCode = null) : IRequest<Result<CompanyDto>>, IMutatingCommand, ICompanyFields;

public sealed class UpdateCompanyCommandValidator : AbstractValidator<UpdateCompanyCommand>
{
    public UpdateCompanyCommandValidator() => CompanyValidation.AddFieldRules(this);
}

public sealed class UpdateCompanyCommandHandler(ICompanyRepository companies, IUnitOfWork uow)
    : IRequestHandler<UpdateCompanyCommand, Result<CompanyDto>>
{
    public async Task<Result<CompanyDto>> Handle(UpdateCompanyCommand request, CancellationToken cancellationToken)
    {
        if (await companies.GetAsync(request.Id, cancellationToken) is not { } company)
        {
            return CrmErrors.CompanyNotFound;
        }

        company.Rename(request.Name!);
        company.UpdateDetails(request.Website, request.Phone, request.Email, request.Industry, request.City, request.State, request.Source);
        company.SetZipCode(request.ZipCode);
        await uow.SaveChangesAsync(cancellationToken);
        return (await companies.GetDtoAsync(company.Id, cancellationToken))!;
    }
}

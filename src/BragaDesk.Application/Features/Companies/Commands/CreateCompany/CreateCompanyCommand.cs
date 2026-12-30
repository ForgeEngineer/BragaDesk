using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Companies.Commands.CreateCompany;

[RequiresModule(AccountModules.CustomerManagement)]
public sealed record CreateCompanyCommand(
    string? Name,
    string? Website,
    string? Phone,
    string? Email,
    string? Industry,
    string? City,
    string? State,
    RelationshipStatus Status = RelationshipStatus.Lead,
    Source Source = Source.Other,
    bool DoNotContact = false,
    IReadOnlyList<string?>? Tags = null,
    string? ZipCode = null) : IRequest<Result<CompanyDto>>, IMutatingCommand, ICompanyFields;

public sealed class CreateCompanyCommandValidator : AbstractValidator<CreateCompanyCommand>
{
    public CreateCompanyCommandValidator()
    {
        CompanyValidation.AddFieldRules(this);
        RuleFor(c => c.Status).IsInEnum();
        RuleFor(c => c.Tags).ValidTags();
    }
}

public sealed class CreateCompanyCommandHandler(ITenantContext tenant, ICompanyRepository companies, IUnitOfWork uow)
    : IRequestHandler<CreateCompanyCommand, Result<CompanyDto>>
{
    public async Task<Result<CompanyDto>> Handle(CreateCompanyCommand request, CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId)
        {
            return CrmErrors.NoAccount;
        }

        var company = Company.Create(accountId, request.Name!, request.Status, request.Source);
        company.UpdateDetails(request.Website, request.Phone, request.Email, request.Industry, request.City, request.State, request.Source);
        company.SetZipCode(request.ZipCode);
        company.SetDoNotContact(request.DoNotContact);
        company.SetTags(request.Tags);

        companies.Add(company);
        await uow.SaveChangesAsync(cancellationToken);
        return (await companies.GetDtoAsync(company.Id, cancellationToken))!;
    }
}

using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.People.Commands;

// ---- Create ----------------------------------------------------------------------------------------------------

/// <summary>Creates a person, optionally in a company of the caller's account (another account's company is a 404).</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record CreatePersonCommand(
    string? Name,
    string? Title,
    string? Email,
    string? Phone,
    string? LinkedInUrl,
    Guid? CompanyId = null,
    RelationshipStatus Status = RelationshipStatus.Lead,
    Source Source = Source.Other,
    bool DoNotContact = false,
    IReadOnlyList<string?>? Tags = null) : IRequest<Result<PersonDto>>, IMutatingCommand, IPersonFields;

public sealed class CreatePersonCommandValidator : AbstractValidator<CreatePersonCommand>
{
    public CreatePersonCommandValidator()
    {
        PersonValidation.AddFieldRules(this);
        RuleFor(p => p.CompanyId).OptionalId();
        RuleFor(p => p.Status).IsInEnum();
        RuleFor(p => p.Tags).ValidTags();
    }
}

public sealed class CreatePersonCommandHandler(
    ITenantContext tenant,
    IPersonRepository people,
    ICompanyRepository companies,
    IUnitOfWork uow) : IRequestHandler<CreatePersonCommand, Result<PersonDto>>
{
    public async Task<Result<PersonDto>> Handle(CreatePersonCommand request, CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId)
        {
            return CrmErrors.NoAccount;
        }

        Company? company = null;
        if (request.CompanyId is { } companyId
            && (company = await companies.GetAsync(companyId, cancellationToken)) is null)
        {
            return CrmErrors.CompanyNotFound;
        }

        var person = Person.Create(accountId, request.Name!, request.CompanyId, request.Status, request.Source);
        person.UpdateDetails(request.Name!, request.Title, request.Email, request.Phone, request.LinkedInUrl, request.Source);
        person.SetDoNotContact(request.DoNotContact);
        person.SetTags(request.Tags);

        people.Add(person);
        await uow.SaveChangesAsync(cancellationToken);
        return person.ToDto(company) with
        {
            DistanceMiles = company is null ? null : await companies.GetDistanceAsync(company, cancellationToken),
        };
    }
}

// ---- Update details ----------------------------------------------------------------------------------------------

/// <summary>Replaces name and contact details. Blank optional values clear the field.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record UpdatePersonCommand(
    Guid Id,
    string? Name,
    string? Title,
    string? Email,
    string? Phone,
    string? LinkedInUrl,
    Source Source) : IRequest<Result<PersonDto>>, IMutatingCommand, IPersonFields;

public sealed class UpdatePersonCommandValidator : AbstractValidator<UpdatePersonCommand>
{
    public UpdatePersonCommandValidator() => PersonValidation.AddFieldRules(this);
}

public sealed class UpdatePersonCommandHandler(IPersonRepository people, ICompanyRepository companies, IUnitOfWork uow)
    : IRequestHandler<UpdatePersonCommand, Result<PersonDto>>
{
    public async Task<Result<PersonDto>> Handle(UpdatePersonCommand request, CancellationToken cancellationToken)
    {
        if (await people.GetAsync(request.Id, cancellationToken) is not { } person)
        {
            return CrmErrors.PersonNotFound;
        }

        person.UpdateDetails(request.Name!, request.Title, request.Email, request.Phone, request.LinkedInUrl, request.Source);
        await uow.SaveChangesAsync(cancellationToken);
        return await person.ToDtoAsync(people, companies, cancellationToken);
    }
}

// ---- Move to / remove from company -------------------------------------------------------------------------------

/// <summary>Links the person to a company of the caller's account. Both ids are ownership-checked.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record MovePersonToCompanyCommand(Guid Id, Guid CompanyId) : IRequest<Result<PersonDto>>, IMutatingCommand;

public sealed class MovePersonToCompanyCommandValidator : AbstractValidator<MovePersonToCompanyCommand>
{
    public MovePersonToCompanyCommandValidator() => RuleFor(c => c.CompanyId).NotEmpty();
}

public sealed class MovePersonToCompanyCommandHandler(IPersonRepository people, ICompanyRepository companies, IUnitOfWork uow)
    : IRequestHandler<MovePersonToCompanyCommand, Result<PersonDto>>
{
    public async Task<Result<PersonDto>> Handle(MovePersonToCompanyCommand request, CancellationToken cancellationToken)
    {
        if (await people.GetAsync(request.Id, cancellationToken) is not { } person)
        {
            return CrmErrors.PersonNotFound;
        }

        if (await companies.GetAsync(request.CompanyId, cancellationToken) is not { } company)
        {
            return CrmErrors.CompanyNotFound;
        }

        person.MoveToCompany(company.Id);
        await uow.SaveChangesAsync(cancellationToken);
        return await person.ToDtoAsync(people, companies, cancellationToken);
    }
}

/// <summary>Unlinks the person; from now on their own status applies.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record RemovePersonFromCompanyCommand(Guid Id) : IRequest<Result<PersonDto>>, IMutatingCommand;

public sealed class RemovePersonFromCompanyCommandHandler(IPersonRepository people, ICompanyRepository companies, IUnitOfWork uow)
    : IRequestHandler<RemovePersonFromCompanyCommand, Result<PersonDto>>
{
    public async Task<Result<PersonDto>> Handle(RemovePersonFromCompanyCommand request, CancellationToken cancellationToken)
    {
        if (await people.GetAsync(request.Id, cancellationToken) is not { } person)
        {
            return CrmErrors.PersonNotFound;
        }

        person.RemoveFromCompany();
        await uow.SaveChangesAsync(cancellationToken);
        return await person.ToDtoAsync(people, companies, cancellationToken);
    }
}

// ---- Status, Do Not Contact, tags ---------------------------------------------------------------------------------

/// <summary>
/// Sets the person's own status. Only meaningful without a company: a linked person shows the company's status,
/// so this returns 422 <c>status_from_company</c> (change the company's status instead).
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record ChangePersonStatusCommand(Guid Id, RelationshipStatus Status) : IRequest<Result<PersonDto>>, IMutatingCommand;

public sealed class ChangePersonStatusCommandValidator : AbstractValidator<ChangePersonStatusCommand>
{
    public ChangePersonStatusCommandValidator() => RuleFor(c => c.Status).IsInEnum();
}

public sealed class ChangePersonStatusCommandHandler(IPersonRepository people, ICompanyRepository companies, IUnitOfWork uow)
    : IRequestHandler<ChangePersonStatusCommand, Result<PersonDto>>
{
    public async Task<Result<PersonDto>> Handle(ChangePersonStatusCommand request, CancellationToken cancellationToken)
    {
        if (await people.GetAsync(request.Id, cancellationToken) is not { } person)
        {
            return CrmErrors.PersonNotFound;
        }

        if (person.CompanyId is not null)
        {
            return Error.Rule(
                ErrorCodes.StatusFromCompany,
                "This person's status comes from their company. Change the company's status instead.");
        }

        person.ChangeStatus(request.Status);
        await uow.SaveChangesAsync(cancellationToken);
        return await person.ToDtoAsync(people, companies, cancellationToken);
    }
}

[RequiresModule(AccountModules.CustomerManagement)]
public sealed record SetPersonDoNotContactCommand(Guid Id, bool DoNotContact) : IRequest<Result<PersonDto>>, IMutatingCommand;

public sealed class SetPersonDoNotContactCommandHandler(IPersonRepository people, ICompanyRepository companies, IUnitOfWork uow)
    : IRequestHandler<SetPersonDoNotContactCommand, Result<PersonDto>>
{
    public async Task<Result<PersonDto>> Handle(SetPersonDoNotContactCommand request, CancellationToken cancellationToken)
    {
        if (await people.GetAsync(request.Id, cancellationToken) is not { } person)
        {
            return CrmErrors.PersonNotFound;
        }

        person.SetDoNotContact(request.DoNotContact);
        await uow.SaveChangesAsync(cancellationToken);
        return await person.ToDtoAsync(people, companies, cancellationToken);
    }
}

[RequiresModule(AccountModules.CustomerManagement)]
public sealed record SetPersonTagsCommand(Guid Id, IReadOnlyList<string?>? Tags) : IRequest<Result<PersonDto>>, IMutatingCommand;

public sealed class SetPersonTagsCommandValidator : AbstractValidator<SetPersonTagsCommand>
{
    public SetPersonTagsCommandValidator() => RuleFor(c => c.Tags).ValidTags();
}

public sealed class SetPersonTagsCommandHandler(IPersonRepository people, ICompanyRepository companies, IUnitOfWork uow)
    : IRequestHandler<SetPersonTagsCommand, Result<PersonDto>>
{
    public async Task<Result<PersonDto>> Handle(SetPersonTagsCommand request, CancellationToken cancellationToken)
    {
        if (await people.GetAsync(request.Id, cancellationToken) is not { } person)
        {
            return CrmErrors.PersonNotFound;
        }

        person.SetTags(request.Tags);
        await uow.SaveChangesAsync(cancellationToken);
        return await person.ToDtoAsync(people, companies, cancellationToken);
    }
}

// ---- Delete -------------------------------------------------------------------------------------------------------

/// <summary>Soft-deletes a person. Refused (409 <c>has_dependents</c>) while they are linked to open deals.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
[ManagerOnly("delete a person")]
public sealed record DeletePersonCommand(Guid Id) : IRequest<Result>, IMutatingCommand;

public sealed class DeletePersonCommandHandler(IPersonRepository people, IClock clock, IUnitOfWork uow)
    : IRequestHandler<DeletePersonCommand, Result>
{
    public async Task<Result> Handle(DeletePersonCommand request, CancellationToken cancellationToken)
    {
        if (await people.GetAsync(request.Id, cancellationToken) is not { } person)
        {
            return CrmErrors.PersonNotFound;
        }

        var openDeals = await people.CountOpenDealsAsync(person.Id, cancellationToken);
        if (openDeals > 0)
        {
            return Error.Conflict(
                ErrorCodes.HasDependents,
                "This person is linked to open deals. Close or reassign them first.",
                new Dictionary<string, object?> { ["dependents"] = new { openDeals } });
        }

        person.MarkDeleted(clock.UtcNow);
        await uow.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

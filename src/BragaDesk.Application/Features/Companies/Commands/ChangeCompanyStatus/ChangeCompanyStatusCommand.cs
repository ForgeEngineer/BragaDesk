using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Companies.Commands.ChangeCompanyStatus;

/// <summary>Sets the company's status, which is also the effective status of its people.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record ChangeCompanyStatusCommand(Guid Id, RelationshipStatus Status) : IRequest<Result<CompanyDto>>, IMutatingCommand;

public sealed class ChangeCompanyStatusCommandValidator : AbstractValidator<ChangeCompanyStatusCommand>
{
    public ChangeCompanyStatusCommandValidator() => RuleFor(c => c.Status).IsInEnum();
}

public sealed class ChangeCompanyStatusCommandHandler(ICompanyRepository companies, IUnitOfWork uow)
    : IRequestHandler<ChangeCompanyStatusCommand, Result<CompanyDto>>
{
    public async Task<Result<CompanyDto>> Handle(ChangeCompanyStatusCommand request, CancellationToken cancellationToken)
    {
        if (await companies.GetAsync(request.Id, cancellationToken) is not { } company)
        {
            return CrmErrors.CompanyNotFound;
        }

        company.ChangeStatus(request.Status);
        await uow.SaveChangesAsync(cancellationToken);
        return (await companies.GetDtoAsync(company.Id, cancellationToken))!;
    }
}

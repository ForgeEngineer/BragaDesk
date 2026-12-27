using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using MediatR;

namespace BragaDesk.Application.Features.Companies.Commands.DeleteCompany;

/// <summary>
/// Soft-deletes a company. Refused (409 <c>has_dependents</c>, with the counts) while it still has non-deleted
/// people or open deals: those must be moved, closed or deleted first. Activities and tasks keep their link (history).
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
[ManagerOnly("delete a company")]
public sealed record DeleteCompanyCommand(Guid Id) : IRequest<Result>, IMutatingCommand;

public sealed class DeleteCompanyCommandHandler(ICompanyRepository companies, IClock clock, IUnitOfWork uow)
    : IRequestHandler<DeleteCompanyCommand, Result>
{
    public async Task<Result> Handle(DeleteCompanyCommand request, CancellationToken cancellationToken)
    {
        if (await companies.GetAsync(request.Id, cancellationToken) is not { } company)
        {
            return CrmErrors.CompanyNotFound;
        }

        var counts = await companies.GetCountsAsync(company.Id, cancellationToken);
        if (counts.People > 0 || counts.OpenDeals > 0)
        {
            return Error.Conflict(
                ErrorCodes.HasDependents,
                "This company still has people or open deals. Move or remove them first.",
                new Dictionary<string, object?>
                {
                    ["dependents"] = new { people = counts.People, openDeals = counts.OpenDeals },
                });
        }

        company.MarkDeleted(clock.UtcNow);
        await uow.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

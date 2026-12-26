using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Companies.Commands.SetCompanyTags;

/// <summary>Replaces all tags (normalized: trimmed, lower-case, distinct). An empty list clears them.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record SetCompanyTagsCommand(Guid Id, IReadOnlyList<string?>? Tags) : IRequest<Result<CompanyDto>>, IMutatingCommand;

public sealed class SetCompanyTagsCommandValidator : AbstractValidator<SetCompanyTagsCommand>
{
    public SetCompanyTagsCommandValidator() => RuleFor(c => c.Tags).ValidTags();
}

public sealed class SetCompanyTagsCommandHandler(ICompanyRepository companies, IUnitOfWork uow)
    : IRequestHandler<SetCompanyTagsCommand, Result<CompanyDto>>
{
    public async Task<Result<CompanyDto>> Handle(SetCompanyTagsCommand request, CancellationToken cancellationToken)
    {
        if (await companies.GetAsync(request.Id, cancellationToken) is not { } company)
        {
            return CrmErrors.CompanyNotFound;
        }

        company.SetTags(request.Tags);
        await uow.SaveChangesAsync(cancellationToken);
        return (await companies.GetDtoAsync(company.Id, cancellationToken))!;
    }
}

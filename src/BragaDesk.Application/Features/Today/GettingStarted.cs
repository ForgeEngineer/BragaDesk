using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using MediatR;

namespace BragaDesk.Application.Features.Today;

/// <summary>
/// The first steps, each true once it was really done: nothing here is ticked by clicking. Whether the list is still shown is the
/// user's own (<c>MeDto.GettingStartedHidden</c>).
/// </summary>
public sealed record GettingStartedDto(bool Address, bool Mailbox, bool Template, bool Company, bool Contact);

[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetGettingStartedQuery : IRequest<Result<GettingStartedDto>>;

public sealed class GetGettingStartedQueryHandler(ITenantContext tenant, IAccountRepository accounts, IGettingStartedRepository repository)
    : IRequestHandler<GetGettingStartedQuery, Result<GettingStartedDto>>
{
    public async Task<Result<GettingStartedDto>> Handle(GetGettingStartedQuery request, CancellationToken cancellationToken)
    {
        if (tenant.UserId is not { } userId || tenant.AccountId is not { } accountId
            || await accounts.GetAsync(accountId, cancellationToken) is not { } account)
        {
            return CrmErrors.NoAccount;
        }

        var facts = await repository.GetAsync(userId, cancellationToken);
        return new GettingStartedDto(!string.IsNullOrWhiteSpace(account.PostalAddress), facts.MailboxConnected, facts.TemplateChecked, facts.HasCompany, facts.ContactMade);
    }
}

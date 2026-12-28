using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Demo;
using BragaDesk.Application.Interfaces;
using MediatR;

namespace BragaDesk.Application.Features.Auth.Queries.GetMe;

/// <summary>The signed-in user and their account, read fresh from the database (not from the token).</summary>
public sealed record GetMeQuery : IRequest<Result<MeDto>>;

public sealed class GetMeQueryHandler(
    ITenantContext tenant,
    IIdentityService identity,
    IAccountRepository accounts,
    ITeamStore team) : IRequestHandler<GetMeQuery, Result<MeDto>>
{
    public async Task<Result<MeDto>> Handle(GetMeQuery request, CancellationToken cancellationToken)
    {
        if (tenant.UserId is not { } userId || tenant.AccountId is not { } accountId)
        {
            return Error.NotFound();
        }

        var user = await identity.FindByIdAsync(userId, cancellationToken);

        // A token whose account no longer matches the user's is treated as stale.
        if (user is null || user.AccountId != accountId)
        {
            return Error.NotFound();
        }

        var account = await accounts.GetSummaryAsync(accountId, cancellationToken);
        if (account is null)
        {
            return Error.NotFound();
        }

        var everybody = await team.GetMembersAsync(cancellationToken);
        return new MeDto(user.Id, user.Email, user.Name, account.Id, account.Name, user.Role, (int)account.Modules)
        {
            IntroductionSeen = user.IntroductionSeen,
            GettingStartedHidden = user.GettingStartedHidden,
            Team = everybody.Where(m => m.IsActive).ToList(),
            LeftTeam = everybody.Where(m => !m.IsActive).ToList(),
            Demo = account.EndsUtc is { } ends ? new DemoDto(ends, account.HasSampleData, user.HasPassword) : null,
        };
    }
}

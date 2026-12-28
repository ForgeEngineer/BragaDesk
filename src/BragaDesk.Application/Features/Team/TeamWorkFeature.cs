using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Time;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Enums;
using MediatR;

namespace BragaDesk.Application.Features.Team;

/// <summary>
/// "Ana called Moonrise Bakery". What was said or written is deliberately not in it: the words of an email reply are only for
/// the user whose mailbox it is.
/// </summary>
/// <param name="With">The company, else the person; null when it was deleted. Only the one it names has its id here.</param>
public sealed record TeamThingDto(
    Guid Id, ActivityType Type, ActivityDirection Direction, DateTime OccurredUtc, Guid ByUserId, string? With, Guid? CompanyId, Guid? PersonId);

/// <summary>What somebody did in the last <see cref="TeamWorkDto.Days"/> days, and what they have to do now.</summary>
/// <param name="Last">The last thing they did, however long ago. Null: nothing yet.</param>
/// <param name="Customers">Companies, and people without one, they are in charge of.</param>
public sealed record TeamMemberWorkDto(
    Guid Id, string Name, string Role, int Calls, int Emails, int Meetings, int Notes, int LinkedInMessages, TeamThingDto? Last,
    int Customers, int OpenTasks, int OverdueTasks);

/// <param name="People">Everybody on the team now: whoever asks first, then by name. Never by how much they did.</param>
/// <param name="Latest">The last things that happened, also what customers did ("Odette called Ana") and what people did who left.</param>
public sealed record TeamWorkDto(int Days, IReadOnlyList<TeamMemberWorkDto> People, IReadOnlyList<TeamThingDto> Latest);

/// <summary>What everybody on the team is doing. The same answer for a manager and a member.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetTeamWorkQuery : IRequest<Result<TeamWorkDto>>;

public sealed class GetTeamWorkQueryHandler(ITenantContext tenant, IAccountRepository accounts, ITeamWorkStore store, IClock clock)
    : IRequestHandler<GetTeamWorkQuery, Result<TeamWorkDto>>
{
    public async Task<Result<TeamWorkDto>> Handle(GetTeamWorkQuery request, CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId || await accounts.GetTimeZoneIdAsync(accountId, cancellationToken) is not { } zone)
        {
            return CrmErrors.NoAccount;
        }

        var (now, today) = (clock.UtcNow, clock.TodayIn(zone));
        return await store.GetAsync(TeamWork.Since(today, zone), now, today, cancellationToken);
    }
}

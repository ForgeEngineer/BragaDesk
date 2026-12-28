using BragaDesk.Application.Features.Team;

namespace BragaDesk.Application.Interfaces;

public interface ITeamWorkStore
{
    /// <summary>A fixed number of queries, however many people there are.</summary>
    /// <param name="sinceUtc">From when on calls, emails, meetings and notes are counted.</param>
    /// <param name="nowUtc">What was logged for later has not happened yet.</param>
    /// <param name="today">The account's: a task due before it is overdue.</param>
    Task<TeamWorkDto> GetAsync(DateTime sinceUtc, DateTime nowUtc, DateOnly today, CancellationToken cancellationToken);
}

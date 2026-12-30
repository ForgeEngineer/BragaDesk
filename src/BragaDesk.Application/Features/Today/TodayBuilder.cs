using BragaDesk.Application.Common.Time;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Today;

namespace BragaDesk.Application.Features.Today;

/// <summary>What the engine said, and what it was told.</summary>
public sealed record BuiltToday(Account Account, DateOnly Today, TodaySettings Settings, TodayFacts Facts, IReadOnlyList<TodayItem> Items);

/// <summary>Reads the facts and runs the engine on them; shared by the page and the number in the menu.</summary>
public sealed class TodayBuilder(ITenantContext tenant, IAccountRepository accounts, ITodayRepository repository, ITeamStore team, IPlaces places, IClock clock)
{
    /// <summary>Null when the token has no account.</summary>
    public async Task<BuiltToday?> BuildAsync(CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId || await accounts.GetAsync(accountId, cancellationToken) is not { } account)
        {
            return null;
        }

        var today = clock.TodayIn(account.TimeZoneId);
        var settings = new TodaySettings(account.TimeZoneId, account.FollowUpCadenceDays, account.FollowUpMaxAttempts, account.StaleDealDays);

        // Asked for only when the order of the new people depends on it. Nothing else on Today looks at distances.
        var start = account.NewContactsNearestFirst ? places.FindStart(account.StartingPlace).Position : null;
        var facts = await repository.GetFactsAsync(start, cancellationToken) with { Team = await team.GetTodayTeamAsync(cancellationToken) };
        return new BuiltToday(account, today, settings, facts, TodayEngine.Build(today, settings, facts));
    }
}

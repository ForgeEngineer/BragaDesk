using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Places;
using BragaDesk.Domain.Today;

namespace BragaDesk.Application.Interfaces;

/// <summary>What Today reads and remembers, for the current account.</summary>
public interface ITodayRepository
{
    /// <summary>Everything the Today engine looks at, in a fixed number of queries.</summary>
    /// <param name="start">Where distances are counted from. Null: the facts have none.</param>
    Task<TodayFacts> GetFactsAsync(GeoPoint? start, CancellationToken cancellationToken);

    /// <summary>
    /// The first of these companies, best to contact first; only those with at least one of <paramref name="focusTags"/> when
    /// there are any.
    /// </summary>
    Task<NewContactPicks> PickNewContactsAsync(IReadOnlyList<Guid> candidates, IReadOnlyList<string> focusTags, int take, CancellationToken cancellationToken);

    /// <summary>The user's snooze of that company or person, and one for everybody, tracked; empty when it was never snoozed.</summary>
    Task<IReadOnlyList<Snooze>> GetSnoozesAsync(Guid? companyId, Guid? personId, Guid userId, CancellationToken cancellationToken);

    void Add(Snooze snooze);
}

/// <param name="Remaining">How many there are in all, picked ones included.</param>
public sealed record NewContactPicks(IReadOnlyList<Guid> CompanyIds, int Remaining);

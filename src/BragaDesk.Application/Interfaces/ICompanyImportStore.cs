using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Import;
using BragaDesk.Domain.Entities;

namespace BragaDesk.Application.Interfaces;

/// <summary>Database side of the company import, for the current account.</summary>
public interface ICompanyImportStore
{
    /// <summary>Name and website of every company of the account, INCLUDING soft-deleted ones (so an import never brings one back).</summary>
    Task<IReadOnlyList<ExistingCompany>> GetExistingAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Runs <paramref name="work"/> in one transaction, one import at a time per account (two confirms of the same file
    /// cannot both create its companies). Rolls back when it fails or throws.
    /// </summary>
    Task<Result<T>> RunExclusiveAsync<T>(Guid accountId, Func<Task<Result<T>>> work, CancellationToken cancellationToken);

    /// <summary>Saves everything in one go.</summary>
    Task SaveAsync(IReadOnlyList<Company> companies, IReadOnlyList<Person> people, IReadOnlyList<Activity> notes, CancellationToken cancellationToken);

    /// <summary>
    /// Has the database count what the saved import added, instead of up to a minute or so later by itself. Call it after the
    /// transaction. Never throws: a failure is logged, and the import stays a success.
    /// </summary>
    Task RefreshStatisticsAsync();
}

using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Application.Interfaces;

/// <summary>
/// Accounts by id. Account is the tenant itself (not <c>IAccountOwned</c>), so callers always pass the id from the
/// token (<see cref="ITenantContext.AccountId"/>), never one from the request.
/// </summary>
public interface IAccountRepository
{
    /// <summary>The account's modules, or null when the account does not exist.</summary>
    Task<AccountModules?> GetModulesAsync(Guid accountId, CancellationToken cancellationToken);

    /// <summary>Id, name and modules of the account, or null when it does not exist.</summary>
    Task<AccountSummary?> GetSummaryAsync(Guid accountId, CancellationToken cancellationToken);

    /// <summary>The account, tracked for changes; null when it does not exist.</summary>
    Task<Account?> GetAsync(Guid accountId, CancellationToken cancellationToken);

    /// <summary>The account's IANA time zone ("today" is computed in it), or null when it does not exist.</summary>
    Task<string?> GetTimeZoneIdAsync(Guid accountId, CancellationToken cancellationToken);
}

public sealed record AccountSummary(Guid Id, string Name, AccountModules Modules)
{
    /// <summary>Only in the demo: when all of it is deleted.</summary>
    public DateTime? EndsUtc { get; init; }

    public bool HasSampleData { get; init; }
}

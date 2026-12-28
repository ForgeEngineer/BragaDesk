using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

public sealed class AccountRepository(AppDbContext db) : IAccountRepository
{
    public async Task<AccountModules?> GetModulesAsync(Guid accountId, CancellationToken cancellationToken) =>
        await db.Accounts
            .AsNoTracking()
            .Where(a => a.Id == accountId)
            .Select(a => (AccountModules?)a.Modules)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<AccountSummary?> GetSummaryAsync(Guid accountId, CancellationToken cancellationToken) =>
        await db.Accounts
            .AsNoTracking()
            .Where(a => a.Id == accountId)
            .Select(a => new AccountSummary(a.Id, a.Name, a.Modules) { EndsUtc = a.EndsUtc, HasSampleData = a.HasSampleData })
            .FirstOrDefaultAsync(cancellationToken);

    public Task<Account?> GetAsync(Guid accountId, CancellationToken cancellationToken) =>
        db.Accounts.FirstOrDefaultAsync(a => a.Id == accountId, cancellationToken);

    public Task<string?> GetTimeZoneIdAsync(Guid accountId, CancellationToken cancellationToken) =>
        db.Accounts
            .AsNoTracking()
            .Where(a => a.Id == accountId)
            .Select(a => a.TimeZoneId)
            .FirstOrDefaultAsync(cancellationToken);
}

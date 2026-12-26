using BragaDesk.Application.Common.Diagnostics;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Import;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

public sealed class CompanyImportStore(AppDbContext db, ILogger<CompanyImportStore> logger) : ICompanyImportStore
{
    // Lifts ONLY the soft-delete filter (the tenant filter stays): an import must recognize a company the user deleted
    // and leave it deleted.
    public async Task<IReadOnlyList<ExistingCompany>> GetExistingAsync(CancellationToken cancellationToken) =>
        await db.Companies
            .IgnoreQueryFilters([QueryFilterNames.SoftDelete])
            .AsNoTracking()
            .OrderBy(c => c.Id)
            .Select(c => new ExistingCompany(c.Name, c.Website, c.IsDeleted))
            .ToListAsync(cancellationToken);

    public async Task<Result<T>> RunExclusiveAsync<T>(Guid accountId, Func<Task<Result<T>>> work, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Writes the account row unchanged only to lock it: a second import of this account waits here.
        await db.Accounts.Where(a => a.Id == accountId)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.UpdatedUtc, a => a.UpdatedUtc), cancellationToken);

        var result = await work();
        if (result.IsSuccess)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }

    public async Task SaveAsync(
        IReadOnlyList<Company> companies,
        IReadOnlyList<Person> people,
        IReadOnlyList<Activity> notes,
        CancellationToken cancellationToken)
    {
        db.Companies.AddRange(companies);
        db.People.AddRange(people);
        db.Activities.AddRange(notes);
        await db.SaveChangesAsync(cancellationToken);
    }

    // Not cancellable: the import is already saved, so a caller who left changes nothing.
    public async Task RefreshStatisticsAsync()
    {
        try
        {
            await db.Database.ExecuteSqlRawAsync("ANALYZE \"Companies\", \"People\", \"Activities\"", CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning("The import is saved, but refreshing the database statistics failed: {Exception}", SafeException.Describe(ex));
        }
    }
}

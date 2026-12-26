using BragaDesk.Application.Common.Results;

namespace BragaDesk.Application.Interfaces;

/// <summary>Saves every change the repositories tracked in this request, in one transaction.</summary>
public interface IUnitOfWork
{
    /// <summary>
    /// Runs work that saves more than once in ONE transaction: kept only when it succeeds, undone after a business error or an
    /// exception.
    /// </summary>
    Task<Result<T>> InTransactionAsync<T>(Func<Task<Result<T>>> work, CancellationToken cancellationToken);

    Task<int> SaveChangesAsync(CancellationToken cancellationToken);
}

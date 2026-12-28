using BragaDesk.Application.Common.Diagnostics;
using BragaDesk.Application.Interfaces;
using BragaDesk.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BragaDesk.Infrastructure.Services;

public sealed class DatabaseTables(IServiceScopeFactory scopes, TimeProvider clock, ILogger<DatabaseTables> logger) : IDatabaseTables
{
    /// <summary>After "old" or no answer: how long that answer stands. Short, so the app goes on by itself once the file was run.</summary>
    private static readonly TimeSpan AskAgainAfter = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _turn = new(1, 1);
    private volatile bool _current;
    private bool _old;
    private bool _said;
    private DateTimeOffset _askAgain = DateTimeOffset.MinValue;

    public async Task<bool> AreOldAsync(CancellationToken cancellationToken)
    {
        if (_current)
        {
            return false;
        }

        await _turn.WaitAsync(cancellationToken);
        try
        {
            if (!_current && clock.GetUtcNow() >= _askAgain)
            {
                await AskAsync(cancellationToken);
            }

            return !_current && _old;
        }
        finally
        {
            _turn.Release();
        }
    }

    private async Task AskAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database;
            var known = database.GetMigrations().ToList();
            var applied = (await database.GetAppliedMigrationsAsync(cancellationToken)).ToHashSet(StringComparer.Ordinal);
            var missing = known.Where(m => !applied.Contains(m)).ToList();

            _old = missing.Count > 0;
            if (!_old)
            {
                _current = true;
                if (_said)
                {
                    logger.LogInformation("The tables of the database fit this version now.");
                }

                if (applied.Except(known).Any())
                {
                    logger.LogWarning("The tables of the database are newer than this version of the app. If you went back on purpose, that is usually fine.");
                }

                return;
            }

            if (!_said)
            {
                logger.LogError(
                    "The tables of the database are older than the app: {Count} changes are missing, the first is {First}. Until they are made, the app only says so. "
                    + "Make the file with tools/migration-script.ps1 and run it in the database (docs/DEPLOY.md). On your own computer: tools/ef.ps1 database update.",
                    missing.Count, missing[0]);
                _said = true;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _old = false;
            logger.LogWarning("The database gave no answer about its tables: {Exception}", SafeException.Describe(ex));
        }

        _askAgain = clock.GetUtcNow() + AskAgainAfter;
    }
}

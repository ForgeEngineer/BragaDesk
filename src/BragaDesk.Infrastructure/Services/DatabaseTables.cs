using BragaDesk.Application.Common.Diagnostics;
using BragaDesk.Application.Features.Demo;
using BragaDesk.Application.Interfaces;
using BragaDesk.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;

namespace BragaDesk.Infrastructure.Services;

public sealed class DatabaseTables(DatabasePreparation preparation, DatabaseTarget target, TimeProvider clock, DemoMode demo, ILogger<DatabaseTables> logger) : IDatabaseTables
{
    /// <summary>After "old" or no answer: how long that answer stands. Short, so the app goes on by itself once the database is ready.</summary>
    private static readonly TimeSpan AskAgainAfter = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _turn = new(1, 1);
    private volatile bool _current;
    private DatabaseState _state = DatabaseState.NoAnswer;
    private bool _said;
    private DateTimeOffset _askAgain = DateTimeOffset.MinValue;

    /// <summary>Why nothing may be done with the database until the next start; null when it isn't so, or nobody could look yet.</summary>
    public string? Refusal { get; private set; }

    /// <summary>Told when that turns out only after the start, because the database gave no answer before.</summary>
    public Action<string>? RefusedLater { get; set; }

    public async Task<DatabaseState> GetStateAsync(CancellationToken cancellationToken)
    {
        if (_current)
        {
            return DatabaseState.Fits;
        }

        await _turn.WaitAsync(cancellationToken);
        try
        {
            if (!_current && Refusal is null && clock.GetUtcNow() >= _askAgain)
            {
                await AskAsync(cancellationToken);
            }

            return _state;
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
            var outcome = await preparation.RunAsync(demo.IsOn, clock.GetUtcNow().UtcDateTime, cancellationToken);
            _state = outcome.State;
            if (outcome.Refusal is { } refusal)
            {
                Refusal = refusal;
                logger.LogError("Nothing is done with this database. {Problem}.", refusal);
                RefusedLater?.Invoke(refusal);
                return;
            }

            if (outcome.State == DatabaseState.Fits)
            {
                _current = true;
                if (_said)
                {
                    logger.LogInformation("The tables of the database fit this version now.");
                }

                if (outcome.IsNewer)
                {
                    logger.LogWarning("The tables of the database are newer than this version of the app. If you went back on purpose, that is usually fine.");
                }

                return;
            }

            if (!_said)
            {
                logger.LogError(
                    "The tables of the database are older than the app: {Count} changes are missing, the first is {First}. Until they are made, the app only says so. {Why}",
                    outcome.Missing!.Count, outcome.Missing[0],
                    outcome.IsNewer ? "It also has changes that this version does not know, so the app changes nothing in it. Use the newest version."
                    : target.UpdateAtStart ? "The app tries again by itself."
                    : "Database:UpdateAtStart is false, so the app does not make them: use the file of tools/migration-script.ps1 (docs/DEPLOY.md), or set it to true.");
                _said = true;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _state = DatabaseState.NoAnswer;
            logger.LogWarning("The database gave no answer about its tables: {Exception}", SafeException.Describe(ex));
        }

        _askAgain = clock.GetUtcNow() + AskAgainAfter;
    }
}

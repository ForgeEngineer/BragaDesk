using BragaDesk.Application.Common.Diagnostics;
using BragaDesk.Application.Interfaces;

namespace BragaDesk.API.BackgroundServices;

/// <summary>
/// Only in the demo: deletes the accounts whose time is over at the start, every hour, and when somebody starts a new one. A
/// server that sleeps deletes them when it wakes up; until then every request of theirs is refused.
/// </summary>
public sealed class DemoCleanupService(IDemoCleanup cleanup, IDatabaseTables tables, ILogger<DemoCleanupService> logger) : BackgroundService, IDemoCleanupSignal
{
    private static readonly TimeSpan Every = TimeSpan.FromHours(1);

    /// <summary>When the database gives no answer, or its tables are still old.</summary>
    private static readonly TimeSpan TryAgainAfter = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Wake()
    {
        try
        {
            _signal.Release();
        }
        catch (SemaphoreFullException)
        {
            // It was told already, and has not looked yet.
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var wait = Every;
            try
            {
                if (await tables.GetStateAsync(stoppingToken) != DatabaseState.Fits)
                {
                    wait = TryAgainAfter;
                }
                else if (await cleanup.RunAsync(stoppingToken) is > 0 and var count)
                {
                    logger.LogInformation("Deleted {Count} demo accounts whose time was over.", count);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Demo accounts could not be deleted; it tries again soon: {Exception}", SafeException.Describe(ex));
                wait = TryAgainAfter;
            }
            catch (OperationCanceledException)
            {
                return;
            }

            try
            {
                await _signal.WaitAsync(wait, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}

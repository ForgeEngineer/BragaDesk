using BragaDesk.Application.Common.Diagnostics;
using BragaDesk.Application.Features.Email;
using BragaDesk.Application.Interfaces;

namespace BragaDesk.API.BackgroundServices;

/// <summary>Runs <see cref="EmailRecovery"/> at the start and every minute. It finishes records; it never sends an email.</summary>
public sealed class EmailRecoveryService(IServiceScopeFactory scopes, ILogger<EmailRecoveryService> logger) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var failing = false;
        using var timer = new PeriodicTimer(Every);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                if (await scope.ServiceProvider.GetRequiredService<IDatabaseTables>().MustWaitAsync(stoppingToken))
                {
                    continue; // already in the log
                }

                var count = await scope.ServiceProvider.GetRequiredService<EmailRecovery>().RunAsync(stoppingToken);
                if (count > 0)
                {
                    logger.LogInformation("Email recovery settled {Count} unfinished emails", count);
                }

                failing = false;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // Said once, not every minute: the database may be down, or the migration not applied yet.
                if (!failing)
                {
                    logger.LogWarning("Email recovery could not run; it tries again every minute: {Exception}", SafeException.Describe(ex));
                }

                failing = true;
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
        while (await NextAsync(timer, stoppingToken));
    }

    private static async Task<bool> NextAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            return await timer.WaitForNextTickAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}

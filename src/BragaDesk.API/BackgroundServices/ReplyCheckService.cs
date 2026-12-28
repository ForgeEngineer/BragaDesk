using BragaDesk.Application.Common.Diagnostics;
using BragaDesk.Application.Features.Replies;
using BragaDesk.Application.Interfaces;

namespace BragaDesk.API.BackgroundServices;

/// <summary>
/// Looks for replies in every connected mailbox, at the start and every five minutes. It only reads: nothing in a mailbox changes
/// and nothing is ever sent.
/// </summary>
public sealed class ReplyCheckService(IServiceScopeFactory scopes, ILogger<ReplyCheckService> logger) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(MailboxReader.CheckEveryMinutes);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var failing = false;
        using var timer = new PeriodicTimer(Every);
        try
        {
            do
            {
                try
                {
                    await RunAsync(stoppingToken);
                    failing = false;
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    // Said once, not every time: the database may be down, or the migration not applied yet.
                    if (!failing)
                    {
                        logger.LogWarning("The check for replies could not run; it tries again every {Minutes} minutes: {Exception}", Every.TotalMinutes, SafeException.Describe(ex));
                    }

                    failing = true;
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // The app is closing.
        }
    }

    /// <summary>One round. Each mailbox has a scope, an account and a user of its own; trouble with one doesn't stop the others.</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        IReadOnlyList<(Guid AccountId, Guid UserId)> readers;
        await using (var scope = scopes.CreateAsyncScope())
        {
            if (await scope.ServiceProvider.GetRequiredService<IDatabaseTables>().MustWaitAsync(ct))
            {
                return; // already in the log
            }

            readers = await scope.ServiceProvider.GetRequiredService<IReplyStore>().GetReadersAsync(ct);
        }

        foreach (var (accountId, userId) in readers)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                scope.ServiceProvider.GetRequiredService<ActingUser>().Become(accountId, userId);
                await scope.ServiceProvider.GetRequiredService<MailboxReader>().CheckAsync(ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                logger.LogError("The mailbox of user {UserId} could not be checked: {Exception}", userId, SafeException.Describe(ex));
            }
        }
    }
}

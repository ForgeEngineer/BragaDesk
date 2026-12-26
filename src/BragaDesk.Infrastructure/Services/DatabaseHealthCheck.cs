using BragaDesk.Application.Common.Diagnostics;
using BragaDesk.Application.Interfaces;
using BragaDesk.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BragaDesk.Infrastructure.Services;

public sealed class DatabaseHealthCheck(AppDbContext db, ILogger<DatabaseHealthCheck> logger) : IDatabaseHealthCheck
{
    public async Task<bool> CanConnectAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await db.Database.CanConnectAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("Database health check failed: {Exception}", SafeException.Describe(ex));
            return false;
        }
    }
}

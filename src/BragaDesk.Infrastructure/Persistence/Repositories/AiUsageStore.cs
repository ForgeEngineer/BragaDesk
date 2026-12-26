using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

public sealed class AiUsageStore(AppDbContext db) : IAiUsageStore
{
    public async Task<AiSpend> GetSpendAsync(DateTime dayStartUtc, DateTime monthStartUtc, CancellationToken cancellationToken)
    {
        var month = db.AiUsages.AsNoTracking().Where(u => u.OccurredUtc >= monthStartUtc);
        return new AiSpend(
            await month.Where(u => u.OccurredUtc >= dayStartUtc).SumAsync(u => u.CostUsd, cancellationToken),
            await month.SumAsync(u => u.CostUsd, cancellationToken));
    }

    public async Task AddAsync(AiUsage usage, CancellationToken cancellationToken)
    {
        db.AiUsages.Add(usage);
        await db.SaveChangesAsync(cancellationToken);
    }
}

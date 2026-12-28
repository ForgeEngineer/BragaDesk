using BragaDesk.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace BragaDesk.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Before every save:
/// 1. sets <see cref="BaseEntity.CreatedUtc"/> / <see cref="BaseEntity.UpdatedUtc"/>;
/// 2. turns a hard delete of <see cref="ISoftDeletable"/> content into a soft delete (user content is never hard-deleted);
/// 3. normalizes every DateTime to UTC (Unspecified is taken as UTC; Local is converted) and truncates it to whole
///    microseconds, the precision of PostgreSQL <c>timestamptz</c>. Without that, the entity (and the DTO a create or
///    edit returns) would keep 100 ns ticks that the database drops, so a later read would differ from the response.
/// </summary>
public sealed class AuditingSaveChangesInterceptor(TimeProvider clock) : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Apply(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Apply(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Apply(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        var now = TruncateToMicroseconds(clock.GetUtcNow().UtcDateTime);

        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State == EntityState.Deleted && entry.Entity is ISoftDeletable)
            {
                entry.State = EntityState.Modified;
                entry.Property(nameof(ISoftDeletable.IsDeleted)).CurrentValue = true;
                entry.Property(nameof(ISoftDeletable.DeletedUtc)).CurrentValue ??= now;
            }

            if (entry.Entity is BaseEntity row)
            {
                switch (entry.State)
                {
                    case EntityState.Added:
                        var written = context is AppDbContext db && db.WrittenEarlier.TryGetValue(row.Id, out var earlier) ? earlier : (Created: now, Updated: now);
                        entry.Property(nameof(BaseEntity.CreatedUtc)).CurrentValue = written.Created;
                        entry.Property(nameof(BaseEntity.UpdatedUtc)).CurrentValue = written.Updated;
                        break;
                    case EntityState.Modified:
                        entry.Property(nameof(BaseEntity.CreatedUtc)).IsModified = false;
                        entry.Property(nameof(BaseEntity.UpdatedUtc)).CurrentValue = now;
                        break;
                }
            }

            if (entry.State is EntityState.Added or EntityState.Modified)
            {
                NormalizeDateTimes(entry);
            }
        }
    }

    private static void NormalizeDateTimes(EntityEntry entry)
    {
        foreach (var property in entry.Properties)
        {
            if (property.CurrentValue is DateTime value)
            {
                var utc = value.Kind switch
                {
                    DateTimeKind.Utc => value,
                    DateTimeKind.Local => value.ToUniversalTime(),
                    _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
                };
                var stored = TruncateToMicroseconds(utc);
                if (stored != value || stored.Kind != value.Kind)
                {
                    property.CurrentValue = stored;
                }
            }
        }
    }

    private static DateTime TruncateToMicroseconds(DateTime value) =>
        new(value.Ticks - (value.Ticks % TimeSpan.TicksPerMicrosecond), value.Kind);
}

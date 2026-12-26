using BragaDesk.Application.Interfaces;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.IntegrationTests.Postgres;

namespace BragaDesk.IntegrationTests.Persistence;

/// <summary>
/// Contexts on the run's PostgreSQL database with the real model, interceptor and query filters; each can be given
/// its own tenant. The database is shared by every test of the run, so tests create their own accounts and only
/// look at those accounts' rows.
/// </summary>
internal static class TestDb
{
    public static AppDbContext CreateContext(Guid? accountId) => CreateContext(new TestTenant { AccountId = accountId });

    public static AppDbContext CreateContext(TestTenant tenant) => TestDatabase.CreateContext(tenant);

    /// <summary>Inserts rows (inserts are not affected by query filters).</summary>
    public static void Seed(params object[] entities)
    {
        using var db = CreateContext(accountId: null);
        db.AddRange(entities);
        db.SaveChanges();
    }
}

/// <summary>A tenant the test can switch; the filters re-read it on every query.</summary>
internal sealed class TestTenant : ITenantContext
{
    public Guid? AccountId { get; set; }

    public Guid? UserId => null;
}

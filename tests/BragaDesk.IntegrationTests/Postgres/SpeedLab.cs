using System.Diagnostics;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.Infrastructure.Persistence.Interceptors;
using BragaDesk.IntegrationTests.Crm;
using BragaDesk.IntegrationTests.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.IntegrationTests.Postgres;

/// <summary>
/// The API on a database of its own, for speed tests. PostgreSQL never collects statistics there by itself (autovacuum is
/// off), and no other test can: so "without statistics", the state right after a bulk load, stays that way until the test
/// calls <see cref="AnalyzeAsync"/>. A query that is only fast with statistics fails here every time, not now and then.
/// </summary>
internal sealed class SpeedLab : IAsyncDisposable
{
    private readonly string _name;
    private readonly string _connectionString;

    private SpeedLab(string name, string connectionString)
    {
        (_name, _connectionString) = (name, connectionString);
        Factory.Settings["ConnectionStrings:DefaultConnection"] = connectionString;
    }

    public BragaDeskApiFactory Factory { get; } = new();

    public static async Task<SpeedLab> CreateAsync()
    {
        var (name, connectionString) = TestDatabase.CreateSeparate();
        var lab = new SpeedLab(name, connectionString);
        await using var db = lab.CreateContext();
        await db.Database.ExecuteSqlRawAsync(
            """
            DO $$
            DECLARE t regclass;
            BEGIN
                FOR t IN SELECT c.oid FROM pg_class c WHERE c.relkind = 'r' AND c.relnamespace = 'public'::regnamespace LOOP
                    EXECUTE format('ALTER TABLE %s SET (autovacuum_enabled = false)', t);
                END LOOP;
            END $$
            """);
        return lab;
    }

    /// <summary>Inserts rows, then checks that PostgreSQL still knows nothing about the tables they went into.</summary>
    public async Task SeedAsync(IEnumerable<object> rows)
    {
        await using var db = CreateContext();
        db.AddRange(rows);
        await db.SaveChangesAsync();
        Assert.Equal(0, await StatisticsAsync());
    }

    public async Task AnalyzeAsync()
    {
        await using var db = CreateContext();
        await db.Database.ExecuteSqlRawAsync("ANALYZE");
        Assert.NotEqual(0, await StatisticsAsync());
    }

    /// <summary>The first call, then several more. Every answer must be a success.</summary>
    public static async Task<Timing> TimeAsync(CrmApi api, string url, int times = 10)
    {
        async Task<long> OnceAsync()
        {
            var watch = Stopwatch.StartNew();
            using var response = await api.Http.GetAsync(url);
            await response.Content.ReadAsStringAsync();
            watch.Stop();
            Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} from {url}");
            return watch.ElapsedMilliseconds;
        }

        var first = await OnceAsync();
        var later = new List<long>();
        for (var i = 0; i < times; i++)
        {
            later.Add(await OnceAsync());
        }

        return new Timing(first, later.Order().ElementAt(times / 2), later.Max());
    }

    public async ValueTask DisposeAsync()
    {
        await Factory.DisposeAsync();
        TestDatabase.DropSeparate(_name);
    }

    private AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>()
                .UseNpgsql(_connectionString)
                .AddInterceptors(new AuditingSaveChangesInterceptor(TimeProvider.System))
                .Options,
            new TestTenant());

    // Column statistics, and tables whose row count PostgreSQL has recorded (-1 until the first ANALYZE or VACUUM).
    private async Task<int> StatisticsAsync()
    {
        await using var db = CreateContext();
        return await db.Database.SqlQuery<int>(
            $"""
             SELECT (SELECT count(*) FROM pg_stats WHERE schemaname = 'public')::int
                  + (SELECT count(*) FROM pg_class WHERE relnamespace = 'public'::regnamespace AND reltuples >= 0
                     AND relname IN ('Companies', 'People', 'Deals', 'Activities', 'Tasks', 'Snoozes'))::int AS "Value"
             """).SingleAsync();
    }
}

/// <summary>Milliseconds: the first call, then the median and slowest of the ones after it.</summary>
internal sealed record Timing(long First, long Median, long Slowest);

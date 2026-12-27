using System.Collections.Concurrent;
using System.Data.Common;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.IntegrationTests.Crm;
using BragaDesk.IntegrationTests.Postgres;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static BragaDesk.IntegrationTests.Import.ImportFiles;

namespace BragaDesk.IntegrationTests.Import;

/// <summary>A confirmed import refreshes PostgreSQL's statistics on the tables it filled, and never fails because of it.</summary>
public sealed class ImportStatisticsTests
{
    private static readonly TestFile File = Csv("Company,Person 1 Name,Why contact\nAcme,Ana,Red door\nZenith,Bo,Blue door\n");

    [Fact]
    public async Task An_import_refreshes_the_statistics_of_the_tables_it_filled()
    {
        await using var lab = await SpeedLab.CreateAsync();      // nothing else collects statistics there
        var api = await CrmApi.SignUpAsync(lab.Factory);

        Task<List<string>> AnalyzedAsync() => lab.Factory.QueryDbAsync(db => db.Database
            .SqlQuery<string>($"SELECT DISTINCT tablename::text AS \"Value\" FROM pg_stats WHERE schemaname = 'public' ORDER BY 1")
            .ToListAsync());

        await api.ReportAsync(await api.PreviewImportAsync(File));
        Assert.Empty(await AnalyzedAsync());

        await api.ImportAsync(File);
        Assert.Equal(["Activities", "Companies", "People"], await AnalyzedAsync());
    }

    [Fact]
    public async Task An_import_is_still_a_success_when_refreshing_the_statistics_fails()
    {
        await using var factory = new BragaDeskApiFactory();
        var log = new Warnings();
        await using var app = factory.WithWebHostBuilder(b => b
            .ConfigureLogging(l => l.AddProvider(log))
            .ConfigureTestServices(s => s.ConfigureDbContext<AppDbContext>(o => o.AddInterceptors(new NoAnalyze()))));
        var signedUp = await CrmApi.SignUpAsync(factory);
        var client = app.CreateClient(new() { HandleCookies = false });
        client.DefaultRequestHeaders.Authorization = signedUp.Http.DefaultRequestHeaders.Authorization;

        var hash = (await signedUp.ReportAsync(await signedUp.PreviewImportAsync(File))).FileHash;
        var report = await signedUp.ReportAsync(await client.PostAsync("/api/v1/import/companies/confirm", File.Form(fileHash: hash)));

        Assert.Equal(2, report.Totals.Companies);
        Assert.Equal(2, (await signedUp.GetAsync<Application.Common.Paging.PagedResult<Application.Features.Companies.CompanyDto>>("/api/v1/companies")).TotalCount);
        var warning = Assert.Single(log.Lines, l => l.Contains("refreshing the database statistics failed"));
        Assert.Contains(nameof(InvalidOperationException), warning);
        Assert.DoesNotContain("secret detail", warning);
    }

    private sealed class NoAnalyze : DbCommandInterceptor
    {
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default) =>
            command.CommandText.StartsWith("ANALYZE", StringComparison.Ordinal)
                ? throw new InvalidOperationException("secret detail")
                : base.NonQueryExecutingAsync(command, eventData, result, cancellationToken);
    }

    private sealed class Warnings : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                Lines.Enqueue(formatter(state, exception));
            }
        }

        public void Dispose()
        {
        }
    }
}

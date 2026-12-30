using System.Net;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Demo;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Today;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.Infrastructure.Persistence.Repositories;
using BragaDesk.Infrastructure.Places;
using BragaDesk.IntegrationTests.Persistence;
using BragaDesk.IntegrationTests.Postgres;

namespace BragaDesk.IntegrationTests.Hosting;

/// <summary>Old tables with rows in them, when a newer version of the app starts.</summary>
[Collection("One at a time: much work for the computer")]
public sealed class DatabaseUpdateTests : DatabaseStartLab
{
    public static TheoryData<string> EarlierVersions
    {
        get
        {
            using var db = Open("Host=localhost;Database=none");
            return new TheoryData<string>(db.Database.GetMigrations().SkipLast(1));
        }
    }

    [Theory]
    [MemberData(nameof(EarlierVersions))]
    public async Task Every_earlier_version_is_brought_up_to_date_and_its_rows_survive(string version)
    {
        var database = await OldAsync(version);
        var columns = await DatabaseCopy.ColumnsAsync(database);
        var rows = await DatabaseCopy.RowsAsync(database, columns);
        Assert.All(["Accounts", "Companies"], table => Assert.NotEmpty(rows[table]));

        using var server = On(database);
        Assert.Equal(HttpStatusCode.OK, (await server.Https().GetAsync("/api/v1/auth/registration")).StatusCode);

        Assert.Contains(Updating, server.Log());
        Assert.Equal(await ExpectedShapeAsync(), await DatabaseCopy.ShapeOfAsync(database));
        Assert.Equal(rows, await DatabaseCopy.RowsAsync(database, columns));
    }

    [Fact]
    public async Task Companies_from_before_there_were_distances_have_one_after_the_update()
    {
        var database = await OldAsync(BeforeNearestFirst);
        using (var server = On(database))
        {
            Assert.Equal(HttpStatusCode.OK, (await server.Https().GetAsync("/api/v1/auth/registration")).StatusCode);
        }

        await using (var db = Open(database))
        {
            var account = await db.Accounts.SingleAsync();
            Assert.Equal((null, false), (account.StartingPlace, account.NewContactsNearestFirst));
            account.SetStartingPlace("Charlotte, NC");
            await db.SaveChangesAsync();
            var tenant = new TestTenant { AccountId = account.Id };
            await using var own = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(database).Options, tenant);
            var companies = await new CompanyRepository(own, tenant, new CensusPlaces(DemoMode.Off)).GetPagedAsync(new CompanyListFilter(), new PaginationRequest { SortBy = "nearest" }, default);
            var old = Assert.Single(companies.Items);
            Assert.Equal(("Cobblewick", null), (old.Name, old.ZipCode));
            Assert.InRange(old.DistanceMiles!.Value, 125, 135);
        }
    }

    [Fact]
    public async Task A_reply_from_before_no_reply_needed_still_waits_after_the_update()
    {
        var database = await OldAsync(BeforeNoReplyNeeded);
        await using (var connection = new Npgsql.NpgsqlConnection(database))
        {
            await connection.OpenAsync();
            var rows = new OldRows(connection);
            var account = await rows.InsertAsync("Accounts", ("Name", "Old Co"));
            var company = await rows.InsertAsync("Companies", ("AccountId", account), ("Name", "Acme"));
            await rows.InsertAsync("Activities", ("AccountId", account), ("CompanyId", company), ("Summary", "They called"), ("Direction", 2));
        }

        using (var server = On(database))
        {
            Assert.Equal(HttpStatusCode.OK, (await server.Https().GetAsync("/api/v1/auth/registration")).StatusCode);
        }

        await using var db = Open(database);
        var acme = await db.Companies.IgnoreQueryFilters().SingleAsync(c => c.Name == "Acme");
        var activities = await db.Activities.IgnoreQueryFilters().AsNoTracking().ToListAsync();
        Assert.All(activities, a => Assert.Equal((null, null, OldRows.Then), (a.NoReplyNeededUtc, a.NoReplyNeededByUserId, a.UpdatedUtc)));

        await using var own = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(database).Options, new TestTenant { AccountId = acme.AccountId });
        var facts = await new TodayRepository(own, new CensusPlaces(DemoMode.Off)).GetFactsAsync(null, default);
        var item = Assert.Single(TodayEngine.Build(new DateOnly(2026, 11, 4), new TodaySettings("America/New_York", 7, 3, 14), facts));
        Assert.Equal(("Acme", TodayReason.Replied), (item.Name, item.Top.Reason));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("empty")]
    [InlineData("old")]
    public async Task Several_starts_at_the_same_moment_do_everything_once(string kind)
    {
        var database = kind == "old" ? await OldAsync(BeforeTeams) : Keep(kind == "empty" ? TestDatabase.CreateEmpty() : TestDatabase.NameSeparate());
        var companies = kind == "old" ? await CountAsync(database, "Companies") : 0;

        var servers = Enumerable.Range(0, 3).Select(_ => On(database)).ToList();
        try
        {
            using var together = new Barrier(servers.Count);
            var answers = await Task.WhenAll(servers.Select(server => Task.Factory.StartNew(
                () =>
                {
                    together.SignalAndWait();
                    return server.Https().GetAsync("/api/v1/auth/registration");
                },
                TaskCreationOptions.LongRunning).Unwrap()));

            Assert.All(answers, answer => Assert.Equal(HttpStatusCode.OK, answer.StatusCode));
            Assert.Single(servers, server => server.Log().Contains(Updating));
            Assert.All(servers, server => Assert.DoesNotContain(" Error ", server.Log()));
        }
        finally
        {
            servers.ForEach(server => server.Dispose());
        }

        Assert.Equal(await ExpectedShapeAsync(), await DatabaseCopy.ShapeOfAsync(database));
        Assert.Equal(companies, await CountAsync(database, "Companies"));
    }

    [Fact]
    public async Task A_step_that_fails_in_the_middle_leaves_everything_as_it_was_and_the_next_start_can_go_on()
    {
        var database = await OldAsync(BeforeTeams);
        await DatabaseCopy.RunAsync(database, "CREATE TABLE \"TeamLinks\" (\"Zq7\" text); INSERT INTO \"TeamLinks\" VALUES ('Zq7 row')"); // in the way of the second of four steps
        var before = await DatabaseCopy.OfAsync(database);

        using (var server = On(database))
        {
            var refused = Assert.Throws<InvalidOperationException>(() => server.Https());
            Assert.StartsWith("Refusing to start. The database could not be updated: the step 20261227181811_AddTeamLinksAndDeactivation failed (SQLSTATE 42P07).", refused.Message);
            var file = server.StartProblem();
            Assert.Contains("the step 20261227181811_AddTeamLinksAndDeactivation failed", file);
            Assert.Contains("Nothing was changed", file);
            AssertNothingPrivate(database, file + server.Log());
        }

        Assert.Equal(before, await DatabaseCopy.OfAsync(database));

        await DatabaseCopy.RunAsync(database, "DROP TABLE \"TeamLinks\"");
        using var next = On(database);
        Assert.Equal(HttpStatusCode.OK, (await next.Https().GetAsync("/api/v1/auth/registration")).StatusCode);
        Assert.Equal(await ExpectedShapeAsync(), await DatabaseCopy.ShapeOfAsync(database));
    }
}

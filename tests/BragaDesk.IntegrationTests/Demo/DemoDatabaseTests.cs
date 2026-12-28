using System.Net;
using BragaDesk.Domain.Entities;
using BragaDesk.Infrastructure.Demo;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.IntegrationTests.Auth;
using BragaDesk.IntegrationTests.Crm;
using BragaDesk.IntegrationTests.Persistence;
using BragaDesk.IntegrationTests.Postgres;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace BragaDesk.IntegrationTests.Demo;

/// <summary>The demo deletes accounts, so it must never work on a database with real ones, nor the other way round.</summary>
public sealed class DemoDatabaseTests
{
    [Fact]
    public async Task The_demo_marks_an_empty_database_once_and_starts_on_it_again()
    {
        using var lab = new DemoLab();
        Assert.Equal(HttpStatusCode.OK, (await lab.Start(isDemo: true).CreateClient().GetAsync("/api/v1/auth/registration")).StatusCode);
        Assert.Equal(1, await lab.CountAsync("DemoMarks"));
        await using var db = lab.Open();
        var marked = (await db.DemoMarks.SingleAsync()).MarkedUtc;

        var second = lab.Start(isDemo: true);
        await Visitor.LookAroundAsync(second); // now there are accounts, and with the mark that is fine
        lab.Start(isDemo: true).CreateClient();
        Assert.Equal(marked, (await db.DemoMarks.AsNoTracking().SingleAsync()).MarkedUtc);
    }

    [Fact]
    public async Task The_demo_refuses_to_start_on_a_database_with_an_account_and_changes_nothing()
    {
        using var lab = new DemoLab();
        await using var db = lab.Open();
        db.Accounts.Add(Account.Create("A real business"));
        await db.SaveChangesAsync();

        var refused = Assert.Throws<InvalidOperationException>(() => lab.Start(isDemo: true).CreateClient());
        Assert.StartsWith("Refusing to start. ", refused.Message);
        Assert.Contains(DemoDatabase.HasRealAccounts, refused.Message);
        Assert.Equal(0, await lab.CountAsync("DemoMarks"));
        Assert.Equal(1, await lab.CountAsync("Accounts"));

        // The normal app has nothing against it, and doesn't mark it either.
        Assert.Equal(HttpStatusCode.OK, (await lab.Start(isDemo: false).CreateClient().GetAsync("/health")).StatusCode);
        Assert.Equal(0, await lab.CountAsync("DemoMarks"));
    }

    [Fact]
    public async Task The_normal_app_refuses_to_start_on_the_database_of_the_demo()
    {
        using var lab = new DemoLab();
        lab.Start(isDemo: true).CreateClient();
        var refused = Assert.Throws<InvalidOperationException>(() => lab.Start(isDemo: false).CreateClient());
        Assert.Contains(DemoDatabase.BelongsToDemo, refused.Message);
        Assert.Equal(1, await lab.CountAsync("DemoMarks"));
    }

    [Fact]
    public async Task Old_tables_don_t_hide_that_it_is_the_wrong_database()
    {
        var (name, connectionString) = TestDatabase.CreateSeparate();
        try
        {
            await using (var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options, new TestTenant()))
            {
                await db.GetService<IMigrator>().MigrateAsync("20261227181811_AddTeamLinksAndDeactivation");
                await db.Database.ExecuteSqlRawAsync("CREATE TABLE x AS SELECT 1 AS one"); // anything: only accounts count
            }

            // No account yet: with the update turned off it starts, and waits for the tables.
            using (var app = new BragaDeskApiFactory { Database = connectionString, IsDemo = true, Settings = { ["Database:UpdateAtStart"] = "false" } })
            {
                Assert.Equal(HttpStatusCode.ServiceUnavailable, (await app.CreateClient().GetAsync("/api/v1/auth/registration")).StatusCode);
            }

            using (var normal = new BragaDeskApiFactory { Database = connectionString, Settings = { ["Database:UpdateAtStart"] = "false" } })
            {
                Assert.Equal(HttpStatusCode.ServiceUnavailable, (await normal.CreateClient().GetAsync("/api/v1/auth/registration")).StatusCode);
            }

            await using (var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options, new TestTenant()))
            {
                var columns = await db.Database.SqlQueryRaw<string>(
                    """
                    SELECT string_agg(quote_ident(column_name), ',' ORDER BY ordinal_position) AS "Value" FROM information_schema.columns
                    WHERE table_name = 'Accounts' AND is_nullable = 'NO' AND column_default IS NULL
                    """).SingleAsync();
                var values = string.Join(',', columns.Split(',').Select(c => c.Trim('"') switch
                {
                    "Id" => "gen_random_uuid()",
                    "Name" or "TimeZoneId" or "OptOutSentence" => "'x'",
                    "CreatedUtc" or "UpdatedUtc" => "now()",
                    "FocusTags" or "NeverUseWords" => "'[]'::jsonb",
                    "AiEnabled" => "false",
                    _ => "1",
                }));
                await db.Database.ExecuteSqlRawAsync($"INSERT INTO \"Accounts\" ({columns}) VALUES ({values})".Replace("{", "{{").Replace("}", "}}"));
            }

            using var demo = new BragaDeskApiFactory { Database = connectionString, IsDemo = true };
            Assert.Contains(DemoDatabase.HasRealAccounts, Assert.Throws<InvalidOperationException>(() => demo.CreateClient()).Message);
        }
        finally
        {
            Npgsql.NpgsqlConnection.ClearAllPools();
            TestDatabase.DropSeparate(name);
        }
    }

    [Fact]
    public async Task When_the_database_gives_no_answer_at_the_start_the_demo_does_nothing_until_it_could_look()
    {
        using var app = new BragaDeskApiFactory { Database = "Host=127.0.0.1;Port=1;Database=bd;Username=x;Password=none;Timeout=2", IsDemo = true };
        await HttpAssert.ProblemAsync(await Visitor.PostAsync(app.CreateBareClient(), "look-around", new { }), HttpStatusCode.ServiceUnavailable, "database_no_answer");
    }

    [Fact]
    public async Task Without_the_switch_nothing_of_the_demo_exists()
    {
        using var lab = new DemoLab();
        var app = lab.Start(isDemo: false);
        var client = app.CreateBareClient();
        foreach (var (button, body) in new[] { ("look-around", (object)new { }), ("register", Visitor.Form(AuthHttp.NewEmail(), true)) })
        {
            await HttpAssert.ProblemAsync(await Visitor.PostAsync(client, button, body), HttpStatusCode.NotFound, "not_found");
        }

        var session = await AuthHttp.RegisterNewAsync(client);
        var me = await client.WithBearer(session.AccessToken).GetStringAsync("/api/v1/auth/me");
        Assert.Contains("\"demo\":null", me);
        await using var db = lab.Open();
        Assert.Null((await db.Accounts.SingleAsync()).EndsUtc);
    }
}

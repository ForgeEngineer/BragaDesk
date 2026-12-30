using System.Net;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.IntegrationTests.Auth;
using BragaDesk.IntegrationTests.Persistence;
using BragaDesk.IntegrationTests.Postgres;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Hosting;

public sealed class OldTablesTests
{
    [Fact]
    public async Task With_the_update_turned_off_old_tables_are_said_clearly_are_never_changed_and_it_goes_on_by_itself_afterwards()
    {
        var (name, connectionString) = TestDatabase.CreateSeparate();
        try
        {
            await using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options, new TestTenant());
            await db.GetService<IMigrator>().MigrateAsync("20261226163153_AddWelcome");
            var before = await db.Database.GetAppliedMigrationsAsync();
            using var server = new Server(("Database:UpdateAtStart", "false"));
            server.Factory.Database = connectionString;
            server.Factory.RunsReplyCheck = server.Factory.RunsEmailRecovery = true; // they must not stumble over the old tables either
            var client = server.Https();

            // The page still comes: it is what shows the message.
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);
            foreach (var answer in new[] { await AuthHttp.LoginAsync(client, "nobody@x.example"), await client.GetAsync("/api/v1/today") })
            {
                var problem = await ProblemAsync(answer, HttpStatusCode.ServiceUnavailable, "database_outdated");
                var text = problem.GetProperty("detail").GetString()!;
                Assert.Contains("If you manage this app", text);
                Assert.Contains("docs/DEPLOY.md", text);
                Assert.DoesNotContain("   at ", problem.ToString());
            }

            var log = server.Log();
            Assert.Contains("older than the app: 4 changes are missing, the first is 20261227135000_AddWhoDidItAndInCharge", log);
            Assert.Contains("Database:UpdateAtStart is false", log);
            Assert.DoesNotContain("42703", log); // nothing tried a column that isn't there
            Assert.DoesNotContain("42P01", log);
            Assert.Equal(before, await db.Database.GetAppliedMigrationsAsync());

            await db.Database.MigrateAsync();
            var waited = System.Diagnostics.Stopwatch.StartNew();
            HttpStatusCode status;
            while ((status = (await AuthHttp.LoginAsync(client, "nobody@x.example")).StatusCode) == HttpStatusCode.ServiceUnavailable && waited.Elapsed < TimeSpan.FromSeconds(20))
            {
                await Task.Delay(500);
            }

            Assert.Equal(HttpStatusCode.Unauthorized, status);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            TestDatabase.DropSeparate(name);
        }
    }
}

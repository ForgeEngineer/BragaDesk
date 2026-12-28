using System.Net;
using System.Diagnostics;
using BragaDesk.Application.Features.Demo;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Entities;
using BragaDesk.Infrastructure.Demo;
using BragaDesk.IntegrationTests.Auth;
using BragaDesk.IntegrationTests.Crm;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace BragaDesk.IntegrationTests.Demo;

public sealed class DemoCleanupTests
{
    /// <summary>Tables that are not about one account.</summary>
    private static readonly Dictionary<Type, string> NothingOfAnAccount = new()
    {
        [typeof(DemoMark)] = "Says that this is the database of the demo.",
        [typeof(IdentityRole<Guid>)] = "The two roles, made by the migration.",
        [typeof(IdentityRoleClaim<Guid>)] = "Belongs to the roles; not used.",
    };

    [Fact]
    public void Every_table_is_deleted_or_says_why_not()
    {
        using var lab = new DemoLab();
        using var db = lab.Open();
        var known = DemoCleanup.Steps.Select(s => s.Row).Concat(NothingOfAnAccount.Keys).ToList();

        // A new table: add it to DemoCleanup.Steps, where the foreign keys allow it.
        Assert.Equal([], db.Model.GetEntityTypes().Select(e => e.ClrType).Except(known).Select(t => t.Name));
        Assert.Equal(known.Count, known.Distinct().Count());
    }

    [Theory]
    [InlineData("nothing is wrong", 0)]
    [InlineData("its time is not over", 1)]
    [InlineData("it has no end", 1)]
    [InlineData("the database has no mark", 1)]
    [InlineData("the app is not the demo", 1)]
    public async Task An_account_is_deleted_only_when_everything_is_as_it_must_be(string what, int left)
    {
        using var lab = new DemoLab();
        await Visitor.LookAroundAsync(lab.App);
        var clock = new FakeClock();
        clock.Set(DateTime.UtcNow.AddHours(what == "its time is not over" ? 23 : 25));
        switch (what)
        {
            case "it has no end":
                await lab.RunAsync("""UPDATE "Accounts" SET "EndsUtc" = NULL""");
                break;
            case "the database has no mark":
                await lab.RunAsync("""DELETE FROM "DemoMarks" """);
                break;
        }

        var deleted = await Cleanup(lab, clock, what == "the app is not the demo" ? DemoMode.Off : new DemoMode(true, 1)).RunAsync(default);
        Assert.Equal(1 - left, deleted);
        Assert.Equal(left, await lab.CountAsync("Accounts"));
        Assert.Equal(left * 25, await lab.CountAsync("Companies"));
    }

    [Fact]
    public async Task Everything_of_the_account_goes_and_nothing_of_the_others()
    {
        using var lab = new DemoLab();
        lab.App.CreateClient();
        var empty = await RowsAsync(lab);
        var ends = await Visitor.LookAroundAsync(lab.App);
        await FillAsync(lab, ends);
        await lab.RunAsync("""UPDATE "Accounts" SET "EndsUtc" = now() - interval '1 minute'""");
        var full = await RowsAsync(lab);

        // So the test can't pass because a table was empty all the time.
        Assert.Equal([], DemoCleanup.Steps.Select(s => Table(lab, s.Row)).Where(t => full[t] == 0));

        await Cleanup(lab, new FakeClock()).RunAsync(default);
        Assert.Equal(empty, await RowsAsync(lab));

        // The same next to somebody whose time is not over.
        var stays = await Visitor.RegisterAsync(lab.App, withSampleData: true);
        await FillAsync(lab, stays);
        var before = await RowsAsync(lab);
        var second = await Visitor.LookAroundAsync(lab.App);
        await FillAsync(lab, second);
        await lab.RunAsync($"""UPDATE "Accounts" SET "EndsUtc" = now() - interval '1 minute' WHERE "Id" = '{second.Api.AccountId}'""");
        Assert.Equal(1, await Cleanup(lab, new FakeClock()).RunAsync(default));
        Assert.Equal(before, await RowsAsync(lab));
    }

    [Fact]
    public async Task Two_at_once_share_the_work_and_an_interrupted_one_leaves_whole_accounts()
    {
        using var lab = new DemoLab();
        for (var i = 0; i < 12; i++)
        {
            await Visitor.LookAroundAsync(lab.App);
        }

        var clock = new FakeClock();
        clock.Set(DateTime.UtcNow.AddHours(25));
        using (var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(120)))
        {
            await Record.ExceptionAsync(() => Cleanup(lab, clock).RunAsync(stop.Token));
        }

        var left = await lab.CountAsync("Accounts");
        Assert.Equal(left * 25, await lab.CountAsync("Companies")); // no account is half there
        Assert.Equal(left * 3, await lab.CountAsync("AspNetUsers"));

        var counts = await Task.WhenAll(Cleanup(lab, clock).RunAsync(default), Cleanup(lab, clock).RunAsync(default));
        Assert.Equal(left, counts.Sum());
        Assert.Equal(0, await lab.CountAsync("Accounts"));
    }

    [Fact]
    public async Task The_app_deletes_by_itself_at_the_start_and_when_somebody_starts_a_new_demo()
    {
        using var lab = new DemoLab();
        var old = await Visitor.LookAroundAsync(lab.App);
        await lab.RunAsync("""UPDATE "Accounts" SET "EndsUtc" = now() - interval '1 minute'""");
        await Visitor.LookAroundAsync(lab.App);
        await UntilGoneAsync(lab, old.Api.AccountId);
        await HttpAssert.ProblemAsync(await AuthHttp.RefreshAsync(lab.App.CreateBareClient(), old.RefreshToken), HttpStatusCode.Unauthorized, "auth.demo_ended"); // gone says the same as over

        await lab.RunAsync("""UPDATE "Accounts" SET "EndsUtc" = now() - interval '1 minute'""");
        lab.Start(isDemo: true).CreateClient();
        await UntilAsync(async () => await lab.CountAsync("Accounts") == 0);
    }

    private static Task UntilGoneAsync(DemoLab lab, Guid accountId) => UntilAsync(async () =>
    {
        await using var db = lab.Open();
        return !await db.Accounts.AnyAsync(a => a.Id == accountId);
    });

    private static async Task UntilAsync(Func<Task<bool>> done)
    {
        var waited = Stopwatch.StartNew();
        while (!await done())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20), "It was not deleted in 20 seconds.");
            await Task.Delay(50);
        }
    }

    internal static IDemoCleanup Cleanup(DemoLab lab, IClock clock, DemoMode? mode = null) =>
        new DemoCleanup(lab.App.Services.GetRequiredService<IServiceScopeFactory>(), mode ?? new DemoMode(true, 1), clock, NullLogger<DemoCleanup>.Instance);

    /// <summary>A row in each table that the sample data leaves empty.</summary>
    private static async Task FillAsync(DemoLab lab, Visitor visitor)
    {
        var (id, user) = (visitor.Api.AccountId, visitor.UserId);
        await AuthHttp.RefreshAsync(lab.App.CreateBareClient(), visitor.RefreshToken); // two tokens, one pointing at the other
        await lab.RunAsync(
            $"""
            INSERT INTO "AspNetUserClaims" ("UserId", "ClaimType", "ClaimValue") VALUES ('{user}', 'x', 'x');
            INSERT INTO "AspNetUserLogins" ("LoginProvider", "ProviderKey", "UserId") VALUES ('x', '{user}', '{user}');
            INSERT INTO "AspNetUserTokens" ("UserId", "LoginProvider", "Name", "Value") VALUES ('{user}', 'x', 'x', 'x');
            UPDATE "SentEmails" s SET "AnswersId" = (SELECT r."Id" FROM "ReceivedEmails" r WHERE r."AccountId" = '{id}' LIMIT 1)
                WHERE s."Id" = (SELECT "Id" FROM "SentEmails" WHERE "AccountId" = '{id}' ORDER BY "StartedUtc" DESC LIMIT 1);
            """);
        await using var db = lab.Open();
        var company = await db.Companies.IgnoreQueryFilters().FirstAsync(c => c.AccountId == id);
        var mailbox = await db.Mailboxes.IgnoreQueryFilters().FirstAsync(m => m.AccountId == id && m.UserId == user);
        db.Add(Persistence.QueryFilterCoverageTests.Samples[typeof(AiUsage)](id, company));
        db.Add(Persistence.QueryFilterCoverageTests.Samples[typeof(Snooze)](id, company));
        db.Add(MailPosition.Create(id, mailbox.Id, Domain.Enums.MailFolderKind.Inbox, 1, DateTime.UtcNow));
        await db.SaveChangesAsync();
        Assert.True((await visitor.Api.SendAsync(HttpMethod.Post, "/api/v1/team/invites", new { email = AuthHttp.NewEmail(), role = "Member" })).IsSuccessStatusCode);
        Assert.True((await visitor.Api.SendAsync(HttpMethod.Delete, $"/api/v1/companies/{(await visitor.Api.CreateCompanyAsync("Deleted")).Id}")).IsSuccessStatusCode);
    }

    private static string Table(DemoLab lab, Type row)
    {
        using var db = lab.Open();
        return db.Model.FindEntityType(row)!.GetTableName()!;
    }

    private static async Task<SortedDictionary<string, int>> RowsAsync(DemoLab lab)
    {
        await using var db = lab.Open();
        var rows = new SortedDictionary<string, int>();
        foreach (var table in db.Model.GetEntityTypes().Select(e => e.GetTableName()!).Distinct())
        {
            rows[table] = await lab.CountAsync(table);
        }

        return rows;
    }
}

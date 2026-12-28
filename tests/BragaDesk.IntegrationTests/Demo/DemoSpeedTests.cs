using System.Diagnostics;
using System.Net;
using BragaDesk.IntegrationTests.Crm;
using Xunit.Abstractions;

namespace BragaDesk.IntegrationTests.Demo;

/// <summary>Alone, because it measures. A visitor gives the demo a few seconds, so these are generous for a slower server.</summary>
[Collection(nameof(HearsEveryConnection))]
public sealed class DemoSpeedTests(ITestOutputHelper output)
{
    private const int Others = 300;

    [Fact]
    public async Task Looking_around_is_quick_with_300_others_and_deleting_them_disturbs_nobody()
    {
        using var lab = new DemoLab();
        await Visitor.LookAroundAsync(lab.App); // the first one also starts everything

        // Without statistics, as right after many visitors came at once.
        await lab.RunAsync("""ALTER TABLE "Companies" SET (autovacuum_enabled = false); ALTER TABLE "Activities" SET (autovacuum_enabled = false)""");
        var filling = Stopwatch.StartNew();
        for (var i = 1; i < Others; i++)
        {
            await Visitor.LookAroundAsync(lab.App);
        }

        output.WriteLine($"{Others - 1} accounts in {filling.Elapsed.TotalSeconds:0.0} s");
        var press = new List<double>();
        Visitor visitor = null!;
        for (var i = 0; i < 10; i++)
        {
            var time = Stopwatch.StartNew();
            visitor = await Visitor.LookAroundAsync(lab.App);
            await OkAsync(visitor, "/api/v1/today");
            press.Add(time.Elapsed.TotalMilliseconds);
        }

        press.Sort();
        output.WriteLine($"Look around until Today is there: middle {press[5]:0} ms, slowest {press[^1]:0} ms");
        Assert.True(press[^1] < 2_000, $"Look around took {press[^1]:0} ms.");

        // All but the last one end now, while that visitor goes on working.
        await lab.RunAsync($"""UPDATE "Accounts" SET "EndsUtc" = now() - interval '1 minute' WHERE "Id" <> '{visitor.Api.AccountId}'""");
        var deleting = Stopwatch.StartNew();
        var work = DemoCleanupTests.Cleanup(lab, new FakeClock()).RunAsync(default);
        var waits = new List<double>();
        while (!work.IsCompleted)
        {
            foreach (var url in new[] { "/api/v1/today", "/api/v1/companies", "/api/v1/deals/board" })
            {
                var time = Stopwatch.StartNew();
                await OkAsync(visitor, url);
                waits.Add(time.Elapsed.TotalMilliseconds);
            }

            var write = Stopwatch.StartNew();
            await visitor.Api.CreateTaskAsync($"Written meanwhile {waits.Count}");
            waits.Add(write.Elapsed.TotalMilliseconds);
        }

        var deleted = await work;
        waits.Sort();
        output.WriteLine($"{deleted} accounts deleted in {deleting.Elapsed.TotalSeconds:0.0} s; {waits.Count} requests meanwhile, middle {waits[waits.Count / 2]:0} ms, slowest {waits[^1]:0} ms");
        Assert.Equal(1, await lab.CountAsync("Accounts"));
        Assert.True(waits.Count > 20, "The visitor hardly did anything meanwhile.");
        Assert.True(waits[^1] < 1_500, $"One request took {waits[^1]:0} ms while accounts were deleted.");
    }

    private static async Task OkAsync(Visitor visitor, string url) => Assert.Equal(HttpStatusCode.OK, (await visitor.Api.Http.GetAsync(url)).StatusCode);
}

using System.Net;
using System.Text.Json;
using BragaDesk.Domain.Enums;
using BragaDesk.IntegrationTests.Crm;
using BragaDesk.IntegrationTests.Team;

namespace BragaDesk.IntegrationTests.Demo;

public sealed class DemoIsolationTests(DemoLab lab) : IClassFixture<DemoLab>
{
    [Fact]
    public async Task No_endpoint_gives_or_changes_anything_of_another_demo_account()
    {
        // Both look around at the same time, so both have the same customers, and only what the first one wrote tells them apart.
        var both = await Task.WhenAll(Visitor.LookAroundAsync(lab.App), Visitor.LookAroundAsync(lab.App));
        var (first, second) = (both[0], both[1]);
        const string secret = "Only-the-first-visitor-wrote-this";
        var world = await WorldAsync(first, secret);
        var before = await DumpAsync(first.Api.AccountId);
        Assert.Contains(secret, before);

        var wrong = new List<string>();
        var withIds = 0;
        foreach (var (endpoint, rule) in EveryEndpointTests.Rules)
        {
            var (status, code, text) = await EveryEndpointTests.AskAsync(second.Api.Http, endpoint, rule, world);
            if (text.Contains(secret, StringComparison.Ordinal) || text.Contains(first.Api.AccountId.ToString(), StringComparison.Ordinal))
            {
                wrong.Add($"{endpoint} shows something of the other account");
            }

            var body = rule.Body?.Invoke(world) is { } b and not HttpContent ? JsonSerializer.Serialize(b) : string.Empty;
            var hasId = endpoint.Contains("{id:guid}") || rule.Query.Contains("{company}") || new[] { world.Company, world.Person, world.Ana.Id }.Any(id => body.Contains(id.ToString()));
            withIds += hasId ? 1 : 0;

            // Not there, or refused before anybody looked. A list filtered by such an id is empty, and there is no snooze to end.
            if (hasId && (int)status < 400 && text != "[]" && endpoint is not "POST api/v1/today/end-snooze")
            {
                wrong.Add($"{endpoint}: {(int)status} {code} with the ids of the other account");
            }

            if ((int)status >= 500)
            {
                wrong.Add($"{endpoint}: {(int)status} {code}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        Assert.True(withIds > 60, $"Only {withIds} endpoints were asked with ids.");
        Assert.Equal(before, await DumpAsync(first.Api.AccountId));
    }

    private async Task<EveryEndpointTests.World> WorldAsync(Visitor visitor, string secret)
    {
        await using var db = lab.Open();
        var id = visitor.Api.AccountId;
        var ana = await db.Users.FirstAsync(u => u.AccountId == id && u.Name == "Ana Torres");
        var world = await EveryEndpointTests.WorldAsync(new Member(visitor.Api, visitor.UserId, "Sam"), new Member(visitor.Api, ana.Id, "Ana"));
        await visitor.Api.CreateCompanyAsync(secret);
        await visitor.Api.CreateTaskAsync(secret);
        await visitor.Api.CreatePersonAsync(secret);
        await visitor.Api.CreateDealAsync(secret, world.Company);
        await visitor.Api.LogAsync(ActivityType.Call, ActivityDirection.Outbound, secret, world.Company);
        await visitor.Api.SendOkAsync<JsonElement>(HttpMethod.Put, "/api/v1/auth/me", new { name = secret });
        return world with
        {
            Email = (await db.SentEmails.IgnoreQueryFilters().FirstAsync(e => e.AccountId == id)).Id,
            Reply = (await db.ReceivedEmails.IgnoreQueryFilters().FirstAsync(r => r.AccountId == id)).Id,
        };
    }

    /// <summary>Every row of the account, as text.</summary>
    private async Task<string> DumpAsync(Guid accountId)
    {
        await using var db = lab.Open();
        var rows = new List<string>();
        foreach (var type in db.Model.GetEntityTypes().Where(e => e.FindProperty("AccountId") is not null))
        {
            var table = type.GetTableName();
            rows.AddRange((await db.Database.SqlQueryRaw<string>(
                $"SELECT to_jsonb(t)::text AS \"Value\" FROM \"{table}\" t WHERE t.\"AccountId\" = '{accountId}'").ToListAsync()).Select(r => $"{table}: {r}"));
        }

        return string.Join('\n', rows.Order(StringComparer.Ordinal));
    }
}

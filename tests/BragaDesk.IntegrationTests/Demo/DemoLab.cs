using System.Net.Http.Headers;
using System.Text.Json;
using BragaDesk.API.Security;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.IntegrationTests.Auth;
using BragaDesk.IntegrationTests.Crm;
using BragaDesk.IntegrationTests.Persistence;
using BragaDesk.IntegrationTests.Postgres;
using Npgsql;

namespace BragaDesk.IntegrationTests.Demo;

/// <summary>A database of its own with all tables, and the app as the public demo on it.</summary>
public sealed class DemoLab : IDisposable
{
    private readonly List<BragaDeskApiFactory> _factories = [];
    private readonly string _name;

    public DemoLab()
    {
        (_name, Database) = TestDatabase.CreateSeparate();
        using var db = Open();
        db.Database.Migrate();
    }

    public string Database { get; }

    /// <summary>The app as the demo, started once.</summary>
    public BragaDeskApiFactory App => field ??= Start(isDemo: true);

    public BragaDeskApiFactory Start(bool isDemo, params (string Key, string Value)[] settings)
    {
        var factory = new BragaDeskApiFactory { Database = Database, IsDemo = isDemo };
        foreach (var (key, value) in settings)
        {
            factory.Settings[key] = value;
        }

        _factories.Add(factory);
        return factory;
    }

    public AppDbContext Open() => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(Database).Options, new TestTenant());

    public async Task<int> CountAsync(string table)
    {
        await using var db = Open();
        return await db.Database.SqlQueryRaw<int>($"SELECT count(*)::int AS \"Value\" FROM \"{table}\"").SingleAsync();
    }

    public async Task RunAsync(string sql)
    {
        await using var db = Open();
        await db.Database.ExecuteSqlRawAsync(sql);
    }

    public void Dispose()
    {
        _factories.ForEach(f => f.Dispose());
        NpgsqlConnection.ClearAllPools();
        TestDatabase.DropSeparate(_name);
    }
}

/// <summary>Somebody who pressed one of the two buttons.</summary>
internal sealed record Visitor(CrmApi Api, Guid UserId, string RefreshToken, JsonElement Me)
{
    public static async Task<Visitor> LookAroundAsync(BragaDeskApiFactory app, string? timeZoneId = null) =>
        await OfAsync(app, await PostAsync(app.CreateBareClient(), "look-around", new { timeZoneId }));

    public static async Task<Visitor> RegisterAsync(BragaDeskApiFactory app, bool withSampleData, string? email = null) =>
        await OfAsync(app, await PostAsync(app.CreateBareClient(), "register", Form(email ?? AuthHttp.NewEmail(), withSampleData)));

    public static object Form(string email, bool withSampleData) =>
        new { email, password = AuthHttp.StrongPassword, name = "Pat Doe", accountName = "Pat's Shop", withSampleData, timeZoneId = "America/Chicago" };

    public static Task<HttpResponseMessage> PostAsync(HttpClient client, string button, object body, string? from = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/demo/{button}") { Content = JsonContent.Create(body) };
        request.Headers.Add(RequireCsrfHeaderAttribute.HeaderName, RequireCsrfHeaderAttribute.HeaderValue);
        request.Headers.Add("Origin", BragaDeskApiFactory.ClientOrigin);
        if (from is not null)
        {
            request.Headers.Add(BragaDeskApiFactory.SenderHeader, from);
        }

        return client.SendAsync(request);
    }

    private static async Task<Visitor> OfAsync(BragaDeskApiFactory app, HttpResponseMessage answer)
    {
        Assert.True(answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync());
        var token = await AuthHttp.AccessTokenAsync(answer);
        var client = app.CreateBareClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var me = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        return new Visitor(CrmApi.ForToken(app, token, me.GetProperty("accountId").GetGuid()), me.GetProperty("userId").GetGuid(), AuthHttp.RefreshTokenFrom(answer)!, me);
    }
}

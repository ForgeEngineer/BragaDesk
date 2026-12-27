using System.Collections.Concurrent;
using System.Net;
using System.Text;
using BragaDesk.Application.Features.Team;
using BragaDesk.Domain.Enums;
using BragaDesk.IntegrationTests.Auth;
using BragaDesk.IntegrationTests.Crm;
using BragaDesk.IntegrationTests.Import;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace BragaDesk.IntegrationTests;

/// <summary>
/// CLAUDE.md §7: the log never holds secrets, tokens, email addresses or what a user typed. Everything the API logs, under
/// the real appsettings.json levels, is captured while requests succeed, are refused, and fail inside the database.
/// </summary>
public sealed class LogPrivacyTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    private const string Typed = "TypedByTheUser";

    [Fact]
    public async Task Nothing_the_user_typed_and_no_secret_reaches_the_log()
    {
        var log = new CapturingProvider();
        using var app = factory.WithWebHostBuilder(b => b.ConfigureLogging(l => l.AddProvider(log)));
        var client = app.CreateClient(new() { HandleCookies = false });

        var session = await AuthHttp.RegisterNewAsync(client, Typed + "Account");
        await AuthHttp.LoginAsync(client, session.Email, Typed + "-Wrong-Passw0rd");
        var second = AuthHttp.RefreshTokenFrom(await AuthHttp.RefreshAsync(client, session.RefreshToken))!;
        await AuthHttp.RefreshAsync(client, session.RefreshToken);                                     // reuse: logs a warning
        await AuthHttp.RefreshAsync(client, second, origin: "https://evil.example");                    // CSRF: logs a warning
        client.WithBearer(session.AccessToken);
        await client.PostAsJsonAsync("/api/v1/auth/change-password", new { currentPassword = Typed + "1", newPassword = Typed + "2" });
        await client.GetAsync($"/api/v1/companies?search={Typed}");
        await client.PostAsJsonAsync("/api/v1/companies", new { name = Typed, email = "not an email " + Typed });
        await client.PostAsync("/api/v1/import/companies/preview", new TestFile("x.xlsx", Encoding.UTF8.GetBytes(Typed)).Form());

        await client.PostAsJsonAsync("/api/v1/templates", new { name = Typed, channel = 2, body = Typed });
        await client.PostAsJsonAsync("/api/v1/templates", new { name = Typed, channel = 2, body = $"{{{Typed}}}" });
        await client.PostAsJsonAsync("/api/v1/tasks", new { title = Typed, dueOn = "2026-01-01" });
        Assert.Contains(Typed, await client.GetStringAsync("/api/v1/today"));

        // The AI: a good answer, two bad ones, a failure, a saved capture and a draft. Neither side of it may reach the log.
        await client.PutAsJsonAsync("/api/v1/account/settings", new { timeZoneId = "America/New_York", followUpCadenceDays = 7, followUpMaxAttempts = 3, staleDealDays = 14, aiEnabled = true, aboutMyWork = Typed });
        factory.Ai.Script(CaptureEndpointsTests.Answer(person: Typed), "AnswerOfTheAi", "AnswerOfTheAi");
        Assert.Contains(Typed, await (await client.PostAsJsonAsync("/api/v1/capture/propose", new { text = $"Talked to {Typed}" })).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync("/api/v1/capture/propose", new { text = Typed })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/capture/confirm", new { contact = new { newPersonName = Typed }, email = $"{Typed}@x.example", tasks = new[] { new { title = Typed } } })).StatusCode);

        // Links: made, opened, wrong, used, and one that fails inside the save.
        var invited = $"{Typed}@invited.example";
        var invite = (await (await client.PostAsJsonAsync("/api/v1/team/invites", new { email = invited, role = "Member" })).Content.ReadFromJsonAsync<InviteLinkDto>())!;
        await client.PostAsJsonAsync("/api/v1/team/invites", new { email = invited, role = "Member" });
        await client.PostAsJsonAsync("/api/v1/auth/invite/open", new { token = invite.Token });
        await client.PostAsJsonAsync("/api/v1/auth/invite/open", new { token = $"{Typed}-invented" });
        Assert.Equal(HttpStatusCode.InternalServerError, (await client.PostAsJsonAsync("/api/v1/auth/invite/accept", new { token = invite.Token, name = $"{Typed}\0", password = AuthHttp.StrongPassword })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/auth/invite/accept", new { token = invite.Token, name = Typed, password = AuthHttp.StrongPassword })).StatusCode);
        var member = (await client.GetFromJsonAsync<TeamPageDto>("/api/v1/team"))!.People.Single(p => p.Role == "Member");
        var reset = (await (await client.PostAsync($"/api/v1/team/members/{member.Id}/reset-link", null)).Content.ReadFromJsonAsync<ResetLinkDto>())!;
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/auth/reset", new { token = reset.Token, password = "An0ther-Horse-Battery" })).StatusCode);

        // PostgreSQL refuses a NUL character, so these fail inside a save and inside a query.
        Assert.Equal(HttpStatusCode.InternalServerError, (await client.PostAsJsonAsync("/api/v1/companies", new { name = $"{Typed}\0" })).StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, (await client.GetAsync($"/api/v1/companies?search={Typed}%00")).StatusCode);

        var text = log.Text;
        Assert.Contains("Refresh token reuse detected", text);      // the capture works
        Assert.Contains("CSRF check failed", text);
        Assert.Contains("import file", text);
        Assert.Contains("SQLSTATE 22021", text);                    // and a failure still says what and where
        Assert.Contains("CompanyRepository", text);
        string[] secrets =
        [
            Typed, "AnswerOfTheAi", invite.Token, reset.Token, "An0ther-Horse-Battery", session.Email, AuthHttp.StrongPassword, session.AccessToken, session.RefreshToken, second, BragaDeskApiFactory.SigningKey,
            new NpgsqlConnectionStringBuilder(Postgres.TestDatabase.ConnectionString).Password!,
        ];
        for (var i = 0; i < secrets.Length; i++)
        {
            // Never prints the secret itself.
            Assert.False(text.Contains(secrets[i], StringComparison.OrdinalIgnoreCase), $"Secret number {i} is in the log.");
        }
    }

    private sealed class CapturingProvider : ILoggerProvider, ILogger
    {
        private readonly ConcurrentQueue<string> _lines = new();

        public string Text => string.Join('\n', _lines);

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            _lines.Enqueue(formatter(state, exception));
            if (state is IEnumerable<KeyValuePair<string, object?>> values)
            {
                _lines.Enqueue(string.Join(' ', values.Select(v => v.Value)));
            }

            if (exception is not null)
            {
                _lines.Enqueue(exception.ToString());
            }
        }

        public void Dispose()
        {
        }
    }
}

using System.Net;
using BragaDesk.API.BackgroundServices;
using BragaDesk.Application.Interfaces;
using BragaDesk.Infrastructure.Mail;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.IntegrationTests.Email;
using BragaDesk.IntegrationTests.Postgres;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BragaDesk.IntegrationTests;

/// <summary>
/// Runs the real API in-process against the run's PostgreSQL database (<see cref="TestDatabase"/>), registered by
/// the API's own <c>SetupDatabase</c>: only the connection string differs. Every factory shares that database, so
/// tests use their own accounts. The "Testing" environment is not Development, so the fail-fast settings check
/// runs too: every required setting below is a real-looking value.
/// </summary>
public sealed class BragaDeskApiFactory : WebApplicationFactory<Program>
{
    public const string Issuer = "bragadesk-tests";
    public const string Audience = "bragadesk-tests-api";
    public const string ClientOrigin = "https://localhost:4200";

    // 64 bytes; test-only, never used outside this project.
    public const string SigningKey = "integration-tests-only-signing-key-0123456789-abcdefghijklmnopqrs";

    /// <summary>The clock handlers see. Real time until a test sets it; tests that set it reset it afterwards.</summary>
    public FakeClock Clock { get; } = new();

    /// <summary>The AI every test gets instead of the real one.</summary>
    public ScriptedModel Ai { get; } = new();

    /// <summary>Mail servers on this computer, for the tests that send. Without it, any attempt to use mail throws.</summary>
    public MailLab? Mail { get; set; }

    /// <summary>
    /// Off in tests: it looks at the emails of every account, and all factories share one database, so it would settle the
    /// unfinished emails another test is looking at.
    /// </summary>
    public bool RunsEmailRecovery { get; set; }

    /// <summary>Off in tests for the same reason. On only with a <see cref="Database"/> of its own.</summary>
    public bool RunsReplyCheck { get; set; }

    /// <summary>"Production" for what only a server does.</summary>
    public string EnvironmentName { get; set; } = "Testing";

    /// <summary>A database of its own (<see cref="TestDatabase.CreateSeparate"/>) instead of the one of the run.</summary>
    public string? Database { get; set; }

    /// <summary>The public demo, with its own pretend mail and prepared AI: it must be safe without the test's stand-ins. Needs a <see cref="Database"/> of its own.</summary>
    public bool IsDemo { get; set; }

    /// <summary>The last changes to the services.</summary>
    public Action<IServiceCollection>? Change { get; set; }

    /// <summary>With this header a request seems to come from another computer; the header itself never reaches the app.</summary>
    public const string SenderHeader = "Test-Sender";

    /// <summary>The folder with this factory's encryption keys, deleted with it.</summary>
    public string KeysPath { get; set; } = Path.Combine(Path.GetTempPath(), $"bd-test-keys-{Guid.NewGuid():N}");

    /// <summary>For a test that starts the app more than once with the same keys, and deletes them itself.</summary>
    public bool KeepsKeys { get; set; }

    /// <summary>Extra settings for one test class; set them before the first client or <see cref="StartOnRealPort"/>.</summary>
    public Dictionary<string, string> Settings { get; } = [];

    /// <summary>Runs the API on Kestrel at a free localhost port, for callers outside this process; returns its base URL.</summary>
    public string StartOnRealPort()
    {
        UseKestrel(0);
        StartServer();
        return ClientOptions.BaseAddress.ToString().TrimEnd('/');
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);
        builder.UseSetting("ConnectionStrings:DefaultConnection", Database ?? TestDatabase.ConnectionString);
        builder.UseSetting("Jwt:Issuer", Issuer);
        builder.UseSetting("Jwt:Audience", Audience);
        builder.UseSetting("Jwt:SigningKey", SigningKey);
        builder.UseSetting("Client:Origin", ClientOrigin);
        builder.UseSetting("Auth:AllowRegistration", "true");
        builder.UseSetting("Anthropic:ApiKey", "not-a-key");
        builder.UseSetting("Anthropic:CaptureModel", "claude-haiku-5-5");
        builder.UseSetting("Anthropic:DraftModel", "claude-sonnet-5-6");

        // Every request in a test run comes from the same (unknown) IP; the rate-limit test lowers these again.
        builder.UseSetting("RateLimiting:CredentialsPermitLimit", "100000");
        builder.UseSetting("RateLimiting:RefreshPermitLimit", "100000");
        builder.UseSetting("RateLimiting:AiPermitLimit", "100000");
        builder.UseSetting("RateLimiting:MailPermitLimit", "100000");
        builder.UseSetting("DataProtection:KeysPath", KeysPath);

        if (IsDemo)
        {
            builder.UseSetting("Demo:Enabled", "true");
            builder.UseSetting("Demo:LookAroundPerHour", "100000");
            builder.UseSetting("Demo:RegisterPerHour", "100000");
        }

        foreach (var (key, value) in Settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services =>
        {
            // Handlers read the time through IClock; tests move it (e.g. near midnight in the account's zone).
            // Tokens and audit stamps still use the real TimeProvider.
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);

            if (IsDemo)
            {
                services.AddSingleton<IStartupFilter, SeemsToComeFrom>();
                Change?.Invoke(services);
                return;
            }

            // Always: no test may ever reach the real AI provider.
            services.RemoveAll<IStructuredModelClient>();
            services.AddSingleton<IStructuredModelClient>(Ai);

            // The same for mail: the real client only together with servers on this computer.
            if (Mail is { } lab)
            {
                services.RemoveAll<MailSafety>();
                services.AddSingleton(new MailSafety(AllowPrivateServers: true));
                services.RemoveAll<MailTrust>();
                services.AddSingleton<MailTrust>(new LabTrust(lab.Root));

                // "localhost" is also ::1, where the lab does not listen, and Windows takes 2 seconds to say so.
                services.RemoveAll<IMailClient>();
                services.AddSingleton<IMailClient>(sp => new MailKitMailClient(
                    sp.GetRequiredService<MailSafety>(), sp.GetRequiredService<MailTrust>(), sp.GetRequiredService<ILogger<MailKitMailClient>>(),
                    (_, _) => Task.FromResult<IPAddress[]>([IPAddress.Loopback])));
            }
            else
            {
                services.RemoveAll<IMailClient>();
                services.AddSingleton<IMailClient, NoMail>();
            }

            // It checks the mailboxes of every account; tests run it themselves.
            if (!RunsReplyCheck)
            {
                services.Remove(services.Single(s => s.ServiceType == typeof(IHostedService) && s.ImplementationType == typeof(ReplyCheckService)));
            }

            if (!RunsEmailRecovery)
            {
                services.Remove(services.Single(s => s.ServiceType == typeof(IHostedService) && s.ImplementationType == typeof(EmailRecoveryService)));
            }

            services.AddSingleton<IStartupFilter, SeemsToComeFrom>();
            Change?.Invoke(services);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && !KeepsKeys && Directory.Exists(KeysPath))
        {
            Directory.Delete(KeysPath, recursive: true);
        }
    }

    private sealed class SeemsToComeFrom : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, go) =>
            {
                if (context.Request.Headers.Remove(SenderHeader, out var sender))
                {
                    context.Connection.RemoteIpAddress = IPAddress.Parse(sender.ToString());
                }

                return go(context);
            });
            next(app);
        };
    }

    /// <summary>A client that does not keep cookies, so tests choose exactly which refresh cookie is sent.</summary>
    public HttpClient CreateBareClient() => CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });

    /// <summary>Runs <paramref name="action"/> against the database with a fresh scope (no tenant in it).</summary>
    public async Task<T> QueryDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    /// <summary>Adds rows directly (inserts are not affected by query filters).</summary>
    public async Task SeedAsync(params object[] entities)
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.AddRange(entities);
        await db.SaveChangesAsync();
    }
}

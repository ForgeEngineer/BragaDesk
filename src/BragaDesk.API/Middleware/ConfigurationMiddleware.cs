using System.Text;
using System.Threading.RateLimiting;
using BragaDesk.API.BackgroundServices;
using BragaDesk.API.Hosting;
using BragaDesk.API.Options;
using BragaDesk.API.Security;
using BragaDesk.Application;
using BragaDesk.Application.Behaviors;
using BragaDesk.Application.Common;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Features.Ai;
using BragaDesk.Application.Features.Auth;
using BragaDesk.Application.Features.Capture;
using BragaDesk.Application.Features.Demo;
using BragaDesk.Application.Features.Email;
using BragaDesk.Application.Features.Messages;
using BragaDesk.Application.Features.Replies;
using BragaDesk.Application.Features.Team;
using BragaDesk.Application.Features.Templates;
using BragaDesk.Application.Features.Today;
using BragaDesk.Application.Interfaces;
using BragaDesk.Infrastructure.Ai;
using BragaDesk.Infrastructure.Demo;
using BragaDesk.Infrastructure.Identity;
using BragaDesk.Infrastructure.Import;
using BragaDesk.Infrastructure.Mail;
using BragaDesk.Infrastructure.Options;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.Infrastructure.Places;
using BragaDesk.Infrastructure.Persistence.Interceptors;
using BragaDesk.Infrastructure.Persistence.Repositories;
using BragaDesk.Infrastructure.Services;
using FluentValidation;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace BragaDesk.API.Middleware;

/// <summary>
/// Composition root: every service registration and the HTTP pipeline. Program.cs only calls these.
/// This file (with Program.cs) is the only API code allowed to reference Infrastructure and EF Core.
/// </summary>
public static class ConfigurationMiddleware
{
    public const string ConnectionStringName = "DefaultConnection";

    /// <summary>The name used before. Read only when <see cref="ConnectionStringName"/> is missing, so older settings keep working.</summary>
    public const string OldConnectionStringName = "Default";

    public const string CorsPolicyName = "Pwa";
    public const string RateLimitedCode = "rate_limited";

    /// <summary>On a server the log also goes into files (<see cref="FileLog"/>): <c>Logs__Folder</c>, else "logs" next to the app.</summary>
    public static WebApplicationBuilder SetupLogFiles(this WebApplicationBuilder builder)
    {
        if (builder.Environment.IsProduction())
        {
            var folder = LogFolder(builder.Configuration, builder.Environment);
            StartProblem.GoesTo(folder);
            builder.Services.AddSingleton<ILoggerProvider>(new FileLog(folder, TimeProvider.System));
        }
        else if (builder.Environment.IsDevelopment())
        {
            StartProblem.GoesToScreen();
        }

        return builder;
    }

    private static string LogFolder(IConfiguration config, IWebHostEnvironment environment) =>
        config["Logs:Folder"] is { } folder && !string.IsNullOrWhiteSpace(folder)
            ? Path.GetFullPath(folder, environment.ContentRootPath)
            : Path.Combine(environment.ContentRootPath, FileLog.FolderName);

    /// <summary>
    /// Fail fast: outside Development, refuse to start when a required setting is missing or still a placeholder; on a server
    /// (Production) also when one is weak or can't be read. Only setting names are reported, never values.
    /// </summary>
    public static WebApplicationBuilder ValidateRequiredSettings(this WebApplicationBuilder builder)
    {
        if (builder.Environment.IsDevelopment())
        {
            return builder;
        }

        var config = builder.Configuration;
        var problems = StartupSettings.Problems(config);
        var connection = FindConnectionString(config);
        if (StartupSettings.IsMissing(connection))
        {
            problems.Insert(0, $"ConnectionStrings:{ConnectionStringName} is missing or a placeholder");
        }

        if (builder.Environment.IsProduction())
        {
            if (!StartupSettings.IsMissing(connection) && DatabaseConnection.Problem(connection!) is { } wrong)
            {
                problems.Insert(0, $"ConnectionStrings:{ConnectionStringName} {wrong}");
            }

            problems.AddRange(StartupSettings.ServerProblems(config, builder.Environment.WebRootPath ?? Path.Combine(builder.Environment.ContentRootPath, "wwwroot")));
        }

        if (problems.Count > 0)
        {
            throw new InvalidOperationException($"{StartProblem.Refusing} " + string.Join("; ", problems.Distinct()) + ".");
        }

        return builder;
    }

    /// <summary>
    /// The public demo, or not (<c>Demo__Enabled</c>). In the demo the parts that talk to mail servers and to the AI are never
    /// registered: <see cref="SetupAi"/> and <see cref="SetupMail"/> put pretend ones in their place.
    /// </summary>
    public static WebApplicationBuilder SetupDemo(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        var options = DemoSettings(builder);
        services.AddSingleton(options.Enabled ? new DemoMode(true, options.MaxAccounts) : DemoMode.Off);
        services.AddSingleton(options.Enabled ? AccountLimits.Demo : AccountLimits.Normal);
        if (!options.Enabled)
        {
            services.AddScoped<IDemoAccounts, NoDemoAccounts>();
            services.AddScoped<INewUserSetup, NothingForNewUsers>();
            return builder;
        }

        services.AddScoped<IDemoAccounts, DemoAccounts>();
        services.AddScoped<INewUserSetup, DemoUserSetup>();
        services.AddSingleton<IDemoCleanup, DemoCleanup>();
        services.AddSingleton<DemoCleanupService>();
        services.AddSingleton<IDemoCleanupSignal>(sp => sp.GetRequiredService<DemoCleanupService>());
        services.AddHostedService(sp => sp.GetRequiredService<DemoCleanupService>());
        return builder;
    }

    private static DemoOptions DemoSettings(WebApplicationBuilder builder) =>
        builder.Configuration.GetSection(DemoOptions.SectionName).Get<DemoOptions>() ?? new DemoOptions();

    /// <summary>
    /// Creates the database or brings it up to date (<see cref="DatabasePreparation"/>). When it is the wrong one, or the update
    /// fails, the app doesn't start. When the database can't be asked now, the app starts, and all of this happens with the first
    /// request that finds it (<see cref="TablesGate"/>).
    /// </summary>
    public static async Task PrepareDatabaseAsync(this WebApplication app)
    {
        var tables = app.Services.GetRequiredService<DatabaseTables>();
        using var patience = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            await tables.GetStateAsync(patience.Token);
        }
        catch (OperationCanceledException)
        {
            app.Logger.LogWarning("The database gave no answer at the start. It is asked again with the first request.");
        }

        if (tables.Refusal is { } problem)
        {
            throw new InvalidOperationException($"{StartProblem.Refusing} {problem}.");
        }

        if (app.Environment.IsProduction())
        {
            var folder = LogFolder(app.Configuration, app.Environment);
            tables.RefusedLater = why => FileLog.WriteStartProblem(folder, $"BragaDesk runs, but does nothing with its database.{Environment.NewLine}{why}.");
        }
    }

    /// <summary>The database to use: the current name, else the old one.</summary>
    public static string? FindConnectionString(IConfiguration configuration) =>
        configuration.GetConnectionString(ConnectionStringName) is { } current && !string.IsNullOrWhiteSpace(current)
            ? current
            : configuration.GetConnectionString(OldConnectionStringName);

    public static WebApplicationBuilder SetupDatabase(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        var limits = builder.Configuration.GetSection(DatabaseOptions.SectionName).Get<DatabaseOptions>() ?? new DatabaseOptions();
        var connectionString = DatabaseConnection.Prepare(
            FindConnectionString(builder.Configuration), limits.MaxConnections, isServer: builder.Environment.IsProduction());

        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<AuditingSaveChangesInterceptor>();
        var isDemo = DemoSettings(builder).Enabled;
        services.AddDbContext<AppDbContext>((sp, options) => options
            .UseNpgsql(connectionString)

            // EF logs these with the whole exception, whose message can quote a value. The exception still reaches
            // GlobalExceptionHandler, which logs it without the message.
            .ConfigureWarnings(w => w.Ignore(CoreEventId.SaveChangesFailed, CoreEventId.QueryIterationFailed))
            .AddInterceptors(isDemo ? [sp.GetRequiredService<AuditingSaveChangesInterceptor>(), new DemoRowLimits()] : [sp.GetRequiredService<AuditingSaveChangesInterceptor>()]));

        services.AddScoped<IUnitOfWork>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddScoped<IAccountRepository, AccountRepository>();
        services.AddScoped<ICompanyRepository, CompanyRepository>();
        services.AddScoped<IPersonRepository, PersonRepository>();
        services.AddScoped<IDealRepository, DealRepository>();
        services.AddScoped<IActivityRepository, ActivityRepository>();
        services.AddScoped<ITaskRepository, TaskRepository>();
        services.AddScoped<ITodayRepository, TodayRepository>();
        services.AddSingleton<IPlaces, CensusPlaces>();
        services.AddScoped<ITeamStore, TeamStore>();
        services.AddScoped<ITeamWorkStore, TeamWorkStore>();
        services.AddScoped<IGettingStartedRepository, GettingStartedRepository>();
        services.AddScoped<IMessageTemplateRepository, MessageTemplateRepository>();
        services.AddSingleton<IStarterTemplates, StarterTemplates>();
        services.AddScoped<IContactNames, ContactNames>();
        services.AddScoped<IEmailStore, EmailStore>();
        services.AddScoped<IReplyStore, ReplyStore>();
        services.AddScoped<IAiUsageStore, AiUsageStore>();
        services.AddScoped<ICompanyImportStore, CompanyImportStore>();
        services.AddScoped<IDatabaseHealthCheck, DatabaseHealthCheck>();
        services.AddSingleton(new DatabaseTarget(connectionString, limits.UpdateAtStart));
        services.AddSingleton<DatabasePreparation>();
        services.AddSingleton<DatabaseTables>();
        services.AddSingleton<IDatabaseTables>(sp => sp.GetRequiredService<DatabaseTables>());

        // Identity core only (no cookie sign-in, no token providers): UserManager, password hashing, lockout.
        services.AddIdentityCore<AppUser>(IdentitySetup.Configure)
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<AppDbContext>();

        return builder;
    }

    public static WebApplicationBuilder SetupAuthentication(this WebApplicationBuilder builder)
    {
        var services = builder.Services;

        services.AddOptions<JwtOptions>().Bind(builder.Configuration.GetSection(JwtOptions.SectionName));
        services.AddOptions<AuthOptions>().Bind(builder.Configuration.GetSection(AuthOptions.SectionName));

        services.AddScoped<IdentityService>();
        services.AddScoped<IIdentityService>(sp => sp.GetRequiredService<IdentityService>());
        services.AddScoped<IUserAccess, UserAccessReader>();
        services.AddScoped<ITeamAdmin, TeamAdmin>();
        services.AddScoped<ITeamLinks, TeamLinks>();
        services.AddScoped<IRefreshTokenService, RefreshTokenService>();
        services.AddScoped<IRegistrationPolicy, RegistrationPolicy>();
        services.AddScoped<IAccessTokenIssuer, JwtAccessTokenIssuer>();
        services.AddScoped<AuthSessionFactory>();

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();

        // Configured from IOptions (not read eagerly) so tests and later config sources apply.
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IOptions<JwtOptions>>((options, jwtOptions) =>
            {
                var jwt = jwtOptions.Value;
                options.MapInboundClaims = false;
                options.Events = new JwtBearerEvents { OnTokenValidated = ActiveUserCheck.OnTokenValidated };
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
                    ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    ClockSkew = TimeSpan.FromSeconds(30),
                    NameClaimType = AppClaimTypes.Email,
                    RoleClaimType = AppClaimTypes.Role,
                };
            });

        // Everything requires a signed-in user unless it opts out with [AllowAnonymous].
        services.AddAuthorizationBuilder()
            .SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        return builder;
    }

    /// <summary>The PWA (Client:Origin) may call the API with credentials (the refresh cookie).</summary>
    public static WebApplicationBuilder SetupCors(this WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<ClientOptions>().Bind(builder.Configuration.GetSection(ClientOptions.SectionName));

        var origin = builder.Configuration[$"{ClientOptions.SectionName}:{nameof(ClientOptions.Origin)}"];
        string[] origins = string.IsNullOrWhiteSpace(origin) ? [] : [origin.TrimEnd('/')];

        builder.Services.AddCors(options => options.AddPolicy(CorsPolicyName, policy => policy
            .WithOrigins(origins)
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials()));

        return builder;
    }

    /// <summary>
    /// Fixed windows: per IP on register/login and on refresh, per user on the AI and on mail. Rejections are 429 ProblemDetails
    /// (code <c>rate_limited</c>) with Retry-After.
    /// </summary>
    public static WebApplicationBuilder SetupRateLimiting(this WebApplicationBuilder builder)
    {
        builder.Services.AddOptions<RateLimitingOptions>().Bind(builder.Configuration.GetSection(RateLimitingOptions.SectionName));

        var demo = DemoSettings(builder);
        builder.Services.AddRateLimiter(options =>
        {
            options.AddPolicy(DemoOptions.LookAroundPolicy, context => PerHour(context, DemoOptions.LookAroundPolicy, demo.LookAroundPerHour));
            options.AddPolicy(DemoOptions.RegisterPolicy, context => PerHour(context, DemoOptions.RegisterPolicy, demo.RegisterPerHour));
            options.AddPolicy(RateLimitingOptions.CredentialsPolicy, context =>
                PerIp(context, RateLimitingOptions.CredentialsPolicy, o => o.CredentialsPermitLimit));
            options.AddPolicy(RateLimitingOptions.RefreshPolicy, context =>
                PerIp(context, RateLimitingOptions.RefreshPolicy, o => o.RefreshPermitLimit));
            options.AddPolicy(RateLimitingOptions.AiPolicy, context =>
                Window(context, RateLimitingOptions.AiPolicy, context.User.GetUserId()?.ToString() ?? "nobody", o => o.AiPermitLimit));
            options.AddPolicy(RateLimitingOptions.MailPolicy, context =>
                Window(context, RateLimitingOptions.MailPolicy, context.User.GetUserId()?.ToString() ?? "nobody", o => o.MailPermitLimit));

            options.OnRejected = async (context, cancellationToken) =>
            {
                var http = context.HttpContext;
                var window = http.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value.WindowSeconds;
                var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var wait)
                    ? (int)Math.Ceiling(wait.TotalSeconds)
                    : window;

                http.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                http.Response.Headers.RetryAfter = Math.Max(1, retryAfter).ToString(System.Globalization.CultureInfo.InvariantCulture);
                await http.RequestServices.GetRequiredService<IProblemDetailsService>().WriteAsync(new ProblemDetailsContext
                {
                    HttpContext = http,
                    ProblemDetails = new ProblemDetails
                    {
                        Status = StatusCodes.Status429TooManyRequests,
                        Title = "Too many requests",
                        Detail = http.Request.Path.StartsWithSegments("/api/v1/demo")
                            ? "Several demos were started from your address in the last hour. Please try again later."
                            : "Too many attempts. Please wait a moment and try again.",
                        Extensions = { ["code"] = RateLimitedCode },
                    },
                });
            };
        });

        return builder;

        static RateLimitPartition<string> PerHour(HttpContext context, string policy, int limit) =>
            RateLimitPartition.GetFixedWindowLimiter($"{policy}:{VisitorAddress.LimitKey(context.Connection.RemoteIpAddress)}", _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit,
                Window = TimeSpan.FromHours(1),
                QueueLimit = 0,
                AutoReplenishment = true,
            });

        static RateLimitPartition<string> PerIp(HttpContext context, string policy, Func<RateLimitingOptions, int> limit) =>
            Window(context, policy, VisitorAddress.LimitKey(context.Connection.RemoteIpAddress), limit);

        static RateLimitPartition<string> Window(HttpContext context, string policy, string who, Func<RateLimitingOptions, int> limit)
        {
            var settings = context.RequestServices.GetRequiredService<IOptions<RateLimitingOptions>>().Value;
            return RateLimitPartition.GetFixedWindowLimiter($"{policy}:{who}", _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = limit(settings),
                Window = TimeSpan.FromSeconds(settings.WindowSeconds),
                QueueLimit = 0,
                AutoReplenishment = true,
            });
        }
    }

    public static WebApplicationBuilder SetupMediator(this WebApplicationBuilder builder)
    {
        builder.Services.AddMediatR(cfg =>
        {
            cfg.RegisterServicesFromAssembly(ApplicationAssembly.Reference);

            // Order matters: is it part of the demo (or of everything but the demo), module check, then read-only check, then validation, then the role.
            cfg.AddOpenBehavior(typeof(DemoGuardBehavior<,>));
            cfg.AddOpenBehavior(typeof(ModuleGuardBehavior<,>));
            cfg.AddOpenBehavior(typeof(ReadOnlyGuardBehavior<,>));
            cfg.AddOpenBehavior(typeof(ValidationBehavior<,>));
            cfg.AddOpenBehavior(typeof(ManagerGuardBehavior<,>));
        });

        builder.Services.AddValidatorsFromAssembly(ApplicationAssembly.Reference, includeInternalTypes: true);

        return builder;
    }

    /// <summary>
    /// The AI. Nothing here is required: without a key or a model the features say they are off. In a Debug build,
    /// <c>Dev__FakeAi</c> replaces the provider with a made-up one that sends nothing.
    /// </summary>
    public static WebApplicationBuilder SetupAi(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddScoped<AccountAiMeter>();
        services.AddScoped<AiRunner>();
        services.AddScoped<CaptureReader>();
        services.AddScoped<DraftWriter>();
        if (DemoSettings(builder).Enabled)
        {
            // Not even the key is read.
            services.AddSingleton<IAiSetup, PreparedAiSetup>();
            services.AddScoped<IAiMeter, DemoAiMeter>();
            services.AddSingleton<IStructuredModelClient, PreparedModelClient>();
            return builder;
        }

        services.AddOptions<AnthropicOptions>().Bind(builder.Configuration.GetSection(AnthropicOptions.SectionName));
        services.AddOptions<DevOptions>().Bind(builder.Configuration.GetSection(DevOptions.SectionName));
        services.AddSingleton<IAiSetup, AiSetup>();
        services.AddScoped<IAiMeter>(sp => sp.GetRequiredService<AccountAiMeter>());

        if (builder.Configuration.GetValue<bool>($"{DevOptions.SectionName}:{nameof(DevOptions.FakeAi)}"))
        {
#if DEBUG
            services.AddSingleton<IStructuredModelClient, BragaDesk.Infrastructure.DevFakes.FakeModelClient>();
#else
            throw new InvalidOperationException("Refusing to start. Dev:FakeAi works only in a Debug build.");
#endif
        }
        else
        {
            services.AddSingleton<IStructuredModelClient, AnthropicModelClient>();
        }

        return builder;
    }

    /// <summary>
    /// The user's own mailbox. Without a folder for the encryption keys, no mailbox can be connected and the rest of the app
    /// works. In a Debug build, <c>Dev__FakeMail</c> replaces the mail servers with a made-up one that sends nothing.
    /// </summary>
    public static WebApplicationBuilder SetupMail(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddSingleton(new MailSafety(AllowPrivateServers: builder.Environment.IsDevelopment()));
        services.AddScoped<UserMailbox>();
        services.AddSingleton<EmailsArriving>();
        services.AddScoped<EmailSender>();
        services.AddScoped<EmailRecovery>();
        services.AddHostedService<EmailRecoveryService>();
        services.AddSingleton<MailboxTurns>();
        services.AddScoped<AnsweredMessages>();
        services.AddScoped<MailboxReader>();
        services.AddScoped<ReplyRecorder>();
        services.AddScoped<ReplyViews>();
        if (DemoSettings(builder).Enabled)
        {
            // Nothing here can open a connection, nothing reads a mailbox, and there is no password to keep.
            services.AddSingleton<IMailPasswordVault, DemoMailVault>();
            services.AddSingleton<IMailClient, PretendMailClient>();
            return builder;
        }

        var keys = builder.Configuration.GetSection(MailKeysOptions.SectionName);
        services.AddOptions<MailKeysOptions>().Bind(keys);
        var settings = keys.Get<MailKeysOptions>() ?? new MailKeysOptions();
        if (settings.Problem() is { } problem)
        {
            throw new InvalidOperationException(
                $"{StartProblem.Refusing} {MailKeysOptions.SectionName}:{nameof(MailKeysOptions.KeysPath)} {problem}.");
        }

        // The name is fixed, so moving the app to another folder doesn't make saved passwords unreadable.
        var protection = services.AddDataProtection().SetApplicationName("BragaDesk");
        if (settings.IsSet)
        {
            protection.PersistKeysToFileSystem(new DirectoryInfo(settings.KeysPath!));
            if (OperatingSystem.IsWindows())
            {
                protection.ProtectKeysWithDpapi(); // the key files are useless to another Windows user
            }
        }

        services.AddSingleton<IMailPasswordVault, MailPasswordVault>();
        services.AddSingleton<MailTrust>();
        services.AddHostedService<ReplyCheckService>();

        if (builder.Configuration.GetValue<bool>($"{DevOptions.SectionName}:{nameof(DevOptions.FakeMail)}"))
        {
#if DEBUG
            services.AddSingleton<IMailClient, BragaDesk.Infrastructure.DevFakes.FakeMailClient>();
#else
            throw new InvalidOperationException("Refusing to start. Dev:FakeMail works only in a Debug build.");
#endif
        }
        else
        {
            services.AddSingleton<IMailClient, MailKitMailClient>();
        }

        return builder;
    }

    public static WebApplicationBuilder SetupServices(this WebApplicationBuilder builder)
    {
        var services = builder.Services;

        services.AddHttpContextAccessor();
        services.AddScoped<ActingUser>();
        services.AddScoped<ITenantContext, HttpTenantContext>();
        services.AddScoped<ActivityBuilder>();
        services.AddScoped<ContactOptOut>();
        services.AddScoped<ContactQuestions>();
        services.AddScoped<MessageRecipients>();
        services.AddScoped<ObservationStore>();
        services.AddScoped<TodayBuilder>();
        services.AddScoped<SnoozeStore>();
        services.AddScoped<IReadOnlyModeChecker, NotReadOnlyChecker>();
        services.AddSingleton<ISpreadsheetReader, ExcelSpreadsheetReader>();

        services.AddProblemDetails(options => options.CustomizeProblemDetails = ctx =>
            ctx.ProblemDetails.Extensions.TryAdd("traceId", ctx.HttpContext.TraceIdentifier));
        services.AddExceptionHandler<GlobalExceptionHandler>();

        // Our handler is the only one that logs an unhandled exception; the framework would write its message too.
        services.Configure<ExceptionHandlerOptions>(o => o.SuppressDiagnosticsCallback = _ => true);

        // Enums are sent as integers (System.Text.Json's default): no string enum converter.
        services.AddControllers()
            .ConfigureApiBehaviorOptions(options =>
            {
                // Model-binding errors use the same 422 + code shape as validator failures.
                options.InvalidModelStateResponseFactory = context =>
                {
                    var problem = new ValidationProblemDetails(context.ModelState)
                    {
                        Status = StatusCodes.Status422UnprocessableEntity,
                        Detail = "One or more fields are invalid.",
                    };
                    problem.Extensions["code"] = ErrorCodes.Validation;
                    problem.Extensions["traceId"] = context.HttpContext.TraceIdentifier;
                    return new UnprocessableEntityObjectResult(problem)
                    {
                        ContentTypes = { "application/problem+json" },
                    };
                };
            });

        return builder;
    }

    /// <summary>What the app needs to be reached by everybody: behind a proxy, only over https, and serving the PWA itself.</summary>
    public static WebApplicationBuilder SetupHosting(this WebApplicationBuilder builder)
    {
        var services = builder.Services;
        services.AddOptions<ProxyOptions>().Bind(builder.Configuration.GetSection(ProxyOptions.SectionName));
        services.AddSingleton<PwaFiles>();
        services.AddHsts(options => options.MaxAge = TimeSpan.FromDays(365)); // this address only: others of the same domain are not ours to decide
        builder.WebHost.ConfigureKestrel(options => options.AddServerHeader = false);
        return builder;
    }

    public static WebApplication SetupPipeline(this WebApplication app)
    {
        var pwa = app.Services.GetRequiredService<PwaFiles>();

        app.UseMiddleware<VisitorAddress>(); // first: everything after it sees the visitor and not the proxy
        app.UseMiddleware<ResponseHeaders>();
        app.UseExceptionHandler();
        if (app.Environment.IsProduction())
        {
            app.UseMiddleware<HttpsOnly>();
            app.UseHsts();
            SayWhatIsUnusual(app);
        }

        app.UseStatusCodePages();
        if (pwa.IsThere)
        {
            app.Use((context, next) => pwa.AnswerDemoFileAsync(context, () => next(context)));
            app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = file => PwaFiles.Describe(file.Context, file.File.Name) });
        }

        app.UseMiddleware<FinishWrites>();
        app.UseMiddleware<TablesGate>();
        app.UseRouting();
        app.UseCors(CorsPolicyName);
        app.Use((context, next) => pwa.AnswerAsync(context, () => next(context)));
        app.UseAuthentication();
        app.UseRateLimiter(); // after authentication: the AI limit is per user
        app.UseAuthorization();

        app.MapControllers();

        return app;
    }

    private static void SayWhatIsUnusual(WebApplication app)
    {
        var config = app.Configuration;
        FileLog.ForgetStartProblem(LogFolder(config, app.Environment));
        if (app.Services.GetRequiredService<DemoMode>().IsOn)
        {
            app.Logger.LogWarning("This is the public demo: every account in this database is deleted when its time is over.");
        }

        app.Logger.LogInformation("BragaDesk {Version} starts.", typeof(Program).Assembly.GetName().Version?.ToString(3));
        if (DatabaseConnection.MayBeUnencrypted(DatabaseConnection.Prepare(FindConnectionString(config), null, isServer: true)!))
        {
            app.Logger.LogWarning("The connection to the database may go over the network without encryption: ConnectionStrings:DefaultConnection says so (SSL Mode).");
        }

        if (string.IsNullOrWhiteSpace(config["Proxy:Networks"]))
        {
            app.Logger.LogWarning("Proxy:Networks is not set. Behind a proxy, all visitors together share the limits for signing in.");
        }
    }
}

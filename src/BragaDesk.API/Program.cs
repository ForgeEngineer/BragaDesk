using BragaDesk.API.Hosting;
using BragaDesk.API.Middleware;

try
{
    var builder = WebApplication.CreateBuilder(args);

    builder.SetupLogFiles();
    builder.ValidateRequiredSettings();
    builder.SetupDemo();
    builder.SetupDatabase();
    builder.SetupAuthentication();
    builder.SetupCors();
    builder.SetupRateLimiting();
    builder.SetupMediator();
    builder.SetupAi();
    builder.SetupMail();
    builder.SetupServices();
    builder.SetupHosting();

    var app = builder.Build();

    await app.PrepareDatabaseAsync();

    app.SetupPipeline();

    await app.RunAsync();
}
catch (Exception ex) when (StartProblem.Show(ex))
{
    Environment.ExitCode = 1;
}
catch (Exception ex) when (ex is not HostAbortedException && StartProblem.Write(ex))
{
    throw; // never reached: Write only writes it down
}

/// <summary>Visible to WebApplicationFactory in the integration tests.</summary>
public partial class Program;

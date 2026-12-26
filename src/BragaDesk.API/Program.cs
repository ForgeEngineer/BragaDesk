using BragaDesk.API.Middleware;

var builder = WebApplication.CreateBuilder(args);

builder.ValidateRequiredSettings();
builder.SetupDatabase();
builder.SetupAuthentication();
builder.SetupCors();
builder.SetupRateLimiting();
builder.SetupMediator();
builder.SetupAi();
builder.SetupMail();
builder.SetupServices();

var app = builder.Build();

app.SetupPipeline();

app.Run();

/// <summary>Visible to WebApplicationFactory in the integration tests.</summary>
public partial class Program;

using BragaDesk.Application.Interfaces;
using BragaDesk.Infrastructure.Identity;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.Infrastructure.Persistence.Interceptors;
using Microsoft.EntityFrameworkCore;
using Npgsql;

// Everything comes in the environment of this process, never on a command line. On success the link is the only output.
var connection = Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection");
var origin = Environment.GetEnvironmentVariable("Client__Origin");
var email = Environment.GetEnvironmentVariable("BD_RESET_EMAIL");
if (string.IsNullOrWhiteSpace(connection) || string.IsNullOrWhiteSpace(origin) || string.IsNullOrWhiteSpace(email))
{
    return Fail("Start this with tools/reset-password.ps1.");
}

if (DatabaseConnection.Problem(connection) is { } problem)
{
    return Fail($"ConnectionStrings__DefaultConnection {problem}.");
}

try
{
    var options = new DbContextOptionsBuilder<AppDbContext>()
        .UseNpgsql(DatabaseConnection.Prepare(connection, maxConnections: 1, isServer: true))
        .AddInterceptors(new AuditingSaveChangesInterceptor(TimeProvider.System))
        .Options;
    await using var db = new AppDbContext(options, new Nobody());
    if ((await db.Database.GetPendingMigrationsAsync()).Any())
    {
        return Fail("The tables of this database are older than this version of the project. Start the app of this version once: it updates them.");
    }

    var token = await ServerResetLinks.CreateAsync(db, email, DateTime.UtcNow, CancellationToken.None);
    if (token is null)
    {
        return Fail("Nobody with this email is active in this database. Check the spelling, and that these are the right settings.");
    }

    Console.Out.WriteLine($"{origin.TrimEnd('/')}/reset#{token}");
    return 0;
}
catch (Exception ex) when (ex is NpgsqlException or DbUpdateException or InvalidOperationException or TimeoutException)
{
    // Never the message: it can name the server or the user.
    var state = (ex as PostgresException ?? ex.InnerException as PostgresException)?.SqlState;
    return Fail($"The database could not be used ({ex.GetType().Name}{(state is null ? string.Empty : $", {state}")}). Check the connection string and that the server can be reached from here.");
}

static int Fail(string text)
{
    Console.Error.WriteLine(text);
    return 1;
}

internal sealed class Nobody : ITenantContext
{
    public Guid? AccountId => null;

    public Guid? UserId => null;
}

using BragaDesk.Application.Interfaces;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace BragaDesk.Infrastructure.Persistence;

/// <summary>
/// Used by <c>dotnet ef</c> only. Reads the connection string from the <c>ConnectionStrings__DefaultConnection</c>
/// environment variable (set by <c>tools/ef.ps1</c> from launchSettings.json), or from its old name
/// <c>ConnectionStrings__Default</c>. There is deliberately no fallback value.
/// </summary>
public sealed class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public const string ConnectionStringVariable = "ConnectionStrings__DefaultConnection";

    /// <summary>The name used before. Read only when the current one is missing.</summary>
    public const string OldConnectionStringVariable = "ConnectionStrings__Default";

    public AppDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable(ConnectionStringVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            connectionString = Environment.GetEnvironmentVariable(OldConnectionStringVariable);
        }

        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"The environment variable {ConnectionStringVariable} is not set. " +
                "Run EF commands through tools/ef.ps1, which reads it from " +
                "src/BragaDesk.API/Properties/launchSettings.json.");
        }

        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(connectionString)
            .Options;

        return new AppDbContext(options, new NoTenant());
    }

    /// <summary>Design time has no caller; filters would match nothing, which is fine for migrations.</summary>
    private sealed class NoTenant : ITenantContext
    {
        public Guid? AccountId => null;

        public Guid? UserId => null;
    }
}

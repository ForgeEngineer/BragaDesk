using System.Data.Common;
using System.Net;
using BragaDesk.Infrastructure.Options;
using Npgsql;

namespace BragaDesk.Infrastructure.Persistence;

/// <summary>
/// The connection string as it is used. On a server it gets what is safe there, unless the string itself says otherwise: a
/// small number of connections, and encryption when the database is on another computer. Elsewhere it is used as it is.
/// </summary>
public static class DatabaseConnection
{
    public static string? Prepare(string? connectionString, int? maxConnections, bool isServer)
    {
        if (string.IsNullOrWhiteSpace(connectionString) || (!isServer && maxConnections is null))
        {
            return connectionString;
        }

        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var written = new DbConnectionStringBuilder { ConnectionString = connectionString }.Keys.Cast<string>()
            .Select(k => k.Replace(" ", string.Empty, StringComparison.Ordinal)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (maxConnections is { } most)
        {
            builder.MaxPoolSize = most;
        }
        else if (!written.Contains("MaximumPoolSize"))
        {
            builder.MaxPoolSize = DatabaseOptions.ServerMaxConnections;
        }

        builder.MinPoolSize = Math.Min(builder.MinPoolSize, builder.MaxPoolSize);
        if (isServer)
        {
            // "Prefer", the normal value, silently goes on without encryption when the server offers none.
            if (!written.Contains("SSLMode") && !IsThisComputer(builder.Host))
            {
                builder.SslMode = SslMode.Require;
            }

            // Asked before anything else, and some connection poolers hang up on a question they don't know.
            if (!written.Contains("GSSEncryptionMode"))
            {
                builder.GssEncryptionMode = GssEncryptionMode.Disable;
            }
        }

        return builder.ConnectionString;
    }

    /// <summary>What is wrong with it, without quoting any of it; null when it can be used.</summary>
    public static string? Problem(string connectionString)
    {
        try
        {
            var builder = new NpgsqlConnectionStringBuilder(connectionString);
            return string.IsNullOrWhiteSpace(builder.Host) ? "names no server (Host)"
                : string.IsNullOrWhiteSpace(builder.Database) ? "names no database (Database)"
                : string.IsNullOrWhiteSpace(builder.Username) ? "names no user (Username)"
                : string.IsNullOrWhiteSpace(builder.Password) ? "has no password (Password)"
                : null;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException or InvalidCastException or KeyNotFoundException)
        {
            return "can't be read. It must look like Host=...;Port=5432;Database=...;Username=...;Password=...";
        }
    }

    /// <summary>It goes over a network and was told not to insist on encryption.</summary>
    public static bool MayBeUnencrypted(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        return builder.SslMode is SslMode.Disable or SslMode.Allow or SslMode.Prefer && !IsThisComputer(builder.Host);
    }

    private static bool IsThisComputer(string? host) =>
        host is null || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address));
}

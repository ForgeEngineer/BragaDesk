using Npgsql;

namespace BragaDesk.IntegrationTests.Persistence;

/// <summary>A whole database as text: to see that nothing in it changed, or that all of the old rows are still there.</summary>
internal static class DatabaseCopy
{
    /// <summary>The columns, indexes and rules of every table, to compare one database with another.</summary>
    public const string Shape = """
        SELECT string_agg(line, E'\n' ORDER BY line) FROM (
            SELECT concat_ws(' ', table_name, column_name, data_type, character_maximum_length, numeric_precision, numeric_scale, is_nullable, column_default) AS line FROM information_schema.columns WHERE table_schema = 'public'
            UNION ALL SELECT indexdef FROM pg_indexes WHERE schemaname = 'public'
            UNION ALL SELECT conrelid::regclass || ' ' || conname || ' ' || pg_get_constraintdef(oid) FROM pg_constraint WHERE connamespace = 'public'::regnamespace) AS all_lines
        """;

    /// <summary>The structure and every row of every table, the list of the steps too.</summary>
    public static async Task<string> OfAsync(string connectionString)
    {
        await using var connection = await OpenAsync(connectionString);
        var rows = await RowsAsync(connection, await ColumnsAsync(connection));
        return await ScalarAsync(connection, Shape) + "\n" + string.Join('\n', rows.OrderBy(r => r.Key, StringComparer.Ordinal).Select(r => $"{r.Key}: {r.Value}"));
    }

    /// <summary>The columns of every table but the list of the steps.</summary>
    public static async Task<Dictionary<string, string>> ColumnsAsync(string connectionString)
    {
        await using var connection = await OpenAsync(connectionString);
        var columns = await ColumnsAsync(connection);
        columns.Remove("__EFMigrationsHistory");
        return columns;
    }

    /// <summary>Every row, only with these columns.</summary>
    public static async Task<Dictionary<string, string>> RowsAsync(string connectionString, Dictionary<string, string> columns)
    {
        await using var connection = await OpenAsync(connectionString);
        return await RowsAsync(connection, columns);
    }

    public static async Task<string> ShapeOfAsync(string connectionString)
    {
        await using var connection = await OpenAsync(connectionString);
        return await ScalarAsync(connection, Shape);
    }

    public static async Task RunAsync(string connectionString, string sql)
    {
        await using var connection = await OpenAsync(connectionString);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<NpgsqlConnection> OpenAsync(string connectionString)
    {
        // Not pooled, so nothing of the tests stays connected to a database that is looked at from outside.
        var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    private static async Task<Dictionary<string, string>> ColumnsAsync(NpgsqlConnection connection)
    {
        await using var command = new NpgsqlCommand(
            "SELECT table_name, string_agg(quote_ident(column_name), ', ' ORDER BY column_name) FROM information_schema.columns WHERE table_schema = 'public' GROUP BY table_name", connection);
        await using var reader = await command.ExecuteReaderAsync();
        var columns = new Dictionary<string, string>();
        while (await reader.ReadAsync())
        {
            columns.Add(reader.GetString(0), reader.GetString(1));
        }

        return columns;
    }

    private static async Task<Dictionary<string, string>> RowsAsync(NpgsqlConnection connection, Dictionary<string, string> columns)
    {
        var rows = new Dictionary<string, string>();
        foreach (var (table, names) in columns)
        {
            rows[table] = await ScalarAsync(connection, $"SELECT string_agg(line, E'\\n' ORDER BY line) FROM (SELECT ROW({names})::text AS line FROM \"{table}\") AS all_rows");
        }

        return rows;
    }

    private static async Task<string> ScalarAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync() as string ?? string.Empty;
    }
}

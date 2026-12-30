using Npgsql;

namespace BragaDesk.IntegrationTests.Persistence;

/// <summary>Rows as plain SQL: the old tables are not the ones the code knows. Columns that must have a value get an empty one.</summary>
internal sealed class OldRows(NpgsqlConnection connection)
{
    /// <summary>What every required time is.</summary>
    public static readonly DateTime Then = new(2026, 11, 3, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>One row in every table that people fill, as far as this version has the table and the column.</summary>
    public static async Task FillAsync(string connectionString)
    {
        var columns = await DatabaseCopy.ColumnsAsync(connectionString);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        var rows = new OldRows(connection);
        async Task<Guid?> AddAsync(string table, params (string Column, object? Value)[] values) => columns.TryGetValue(table, out var has)
            ? await rows.InsertAsync(table, [.. values.Where(v => v.Value is not null && has.Split(", ").Contains($"\"{v.Column}\"")).Select(v => (v.Column, v.Value!))])
            : null;

        var account = await AddAsync("Accounts", ("Name", "Juniper Co"));
        await AddAsync("AspNetUsers", ("AccountId", account), ("Name", "Sam"), ("Email", "sam@x.example"));
        var company = await AddAsync("Companies", ("AccountId", account), ("Name", "Cobblewick"), ("Phone", "704-555-0111"), ("City", "Raleigh"), ("State", "NC"));
        var person = await AddAsync("People", ("AccountId", account), ("CompanyId", company), ("Name", "Odette"));
        var deal = await AddAsync("Deals", ("AccountId", account), ("CompanyId", company), ("Title", "Roof"), ("Value", 4800.50m));
        await AddAsync("Activities", ("AccountId", account), ("PersonId", person), ("Summary", "Talked about the roof"));
        await AddAsync("Tasks", ("AccountId", account), ("DealId", deal), ("Title", "Send the quote"));
        await AddAsync("MessageTemplates", ("AccountId", account), ("Name", "First email"), ("Body", "Hello"));
    }

    public async Task<Guid> InsertAsync(string table, params (string Column, object Value)[] values)
    {
        var id = Guid.CreateVersion7();
        var all = values.ToDictionary(v => v.Column, v => v.Value);
        all["Id"] = id;
        foreach (var (column, type) in await RequiredAsync(table))
        {
            all.TryAdd(column, type switch
            {
                "boolean" => false,
                "integer" => 1,
                "numeric" => 1m,
                "uuid" => Guid.NewGuid(),
                "date" => new DateOnly(2027, 1, 5),
                "timestamp with time zone" => Then,
                "jsonb" => "[]",
                _ => table == "Accounts" && column == "TimeZoneId" ? "America/New_York" : string.Empty,
            });
        }

        await using var insert = new NpgsqlCommand(
            $"INSERT INTO \"{table}\" ({string.Join(", ", all.Keys.Select(k => $"\"{k}\""))}) VALUES ({string.Join(", ", all.Select((v, i) => v.Value is "[]" ? $"${i + 1}::jsonb" : $"${i + 1}"))})",
            connection);
        foreach (var value in all.Values)
        {
            insert.Parameters.Add(new NpgsqlParameter { Value = value });
        }

        await insert.ExecuteNonQueryAsync();
        return id;
    }

    public async Task<Guid?> ReadAsync(string table, string column, Guid id) => await ScalarAsync($"SELECT \"{column}\" FROM \"{table}\" WHERE \"Id\" = $1", id) as Guid?;

    public async Task<DateTime> UpdatedAsync(string table, Guid id) => (DateTime)(await ScalarAsync($"SELECT \"UpdatedUtc\" FROM \"{table}\" WHERE \"Id\" = $1", id))!;

    public async Task<long> FilledAsync(string table, string column, Guid account) =>
        (long)(await ScalarAsync($"SELECT COUNT(\"{column}\") FROM \"{table}\" WHERE \"AccountId\" = $1", account))!;

    public async Task<long> CountAsync(string table, Guid account) => (long)(await ScalarAsync($"SELECT COUNT(*) FROM \"{table}\" WHERE \"AccountId\" = $1", account))!;

    private async Task<object?> ScalarAsync(string sql, Guid id)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.Add(new NpgsqlParameter { Value = id });
        return await command.ExecuteScalarAsync();
    }

    private async Task<List<(string Column, string Type)>> RequiredAsync(string table)
    {
        await using var command = new NpgsqlCommand(
            "SELECT column_name, data_type FROM information_schema.columns WHERE table_schema = 'public' AND table_name = $1 AND is_nullable = 'NO'", connection);
        command.Parameters.Add(new NpgsqlParameter { Value = table });
        await using var reader = await command.ExecuteReaderAsync();
        var columns = new List<(string, string)>();
        while (await reader.ReadAsync())
        {
            columns.Add((reader.GetString(0), reader.GetString(1)));
        }

        return columns;
    }
}

namespace BragaDesk.Application.Common.Time;

/// <summary>
/// Instants from the client: "…Z" arrives as UTC, "…+02:00" as Local (converted to UTC here), and a value with no
/// offset is taken as UTC (the same rule the SaveChanges interceptor applies).
/// </summary>
public static class UtcInstant
{
    public static DateTime From(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    public static DateTime? From(DateTime? value) => value is { } v ? From(v) : null;
}

namespace BragaDesk.Infrastructure.Options;

/// <summary>Bound from <c>Database</c>. The connection string itself is <c>ConnectionStrings__DefaultConnection</c>.</summary>
public sealed class DatabaseOptions
{
    public const string SectionName = "Database";

    /// <summary>On a server, when nothing else is said: a shared database allows few.</summary>
    public const int ServerMaxConnections = 10;

    /// <summary>The most connections open at the same time. Empty: what the connection string says, else a small number on a server.</summary>
    public int? MaxConnections { get; set; }

    /// <summary>Whether the app creates its database and brings the tables up to date when it starts. False: a person does it.</summary>
    public bool UpdateAtStart { get; set; } = true;
}

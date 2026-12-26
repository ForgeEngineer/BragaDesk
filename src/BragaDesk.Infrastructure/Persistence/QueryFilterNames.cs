namespace BragaDesk.Infrastructure.Persistence;

/// <summary>
/// Names of the global query filters. Use them with <c>IgnoreQueryFilters([...])</c> to lift one filter only,
/// and comment why at every such call.
/// </summary>
public static class QueryFilterNames
{
    public const string Tenant = "Tenant";
    public const string SoftDelete = "SoftDelete";
}

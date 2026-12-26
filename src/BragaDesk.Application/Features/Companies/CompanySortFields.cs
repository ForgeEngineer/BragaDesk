namespace BragaDesk.Application.Features.Companies;

/// <summary>Fields a company list may be sorted by (case-insensitive). The default is <see cref="Name"/>.</summary>
public static class CompanySortFields
{
    public const string Name = "name";
    public const string CreatedUtc = "createdUtc";
    public const string UpdatedUtc = "updatedUtc";

    /// <summary>
    /// Best to contact first: a primary contact with a phone, email or LinkedIn; then companies that can be reached some other
    /// way; then the rest, and anyone Do Not Contact. By name within each group. sortDescending is ignored.
    /// </summary>
    public const string BestContact = "bestContact";

    public static readonly IReadOnlySet<string> All =
        new HashSet<string>([Name, CreatedUtc, UpdatedUtc, BestContact], StringComparer.OrdinalIgnoreCase);
}

namespace BragaDesk.Infrastructure.Persistence.Repositories;

/// <summary>
/// List search is a case-insensitive "contains" on PostgreSQL: <c>column ILIKE '%term%'</c> through
/// <c>EF.Functions.ILike(column, SearchPattern.Contains(term), SearchPattern.Escape)</c>. The term is a parameter;
/// <c>%</c>, <c>_</c> and the escape character in it are escaped, so they match themselves, not "anything".
/// </summary>
internal static class SearchPattern
{
    public const string Escape = "\\";

    public static string Contains(string term) =>
        "%" + term.Replace(Escape, Escape + Escape).Replace("%", Escape + "%").Replace("_", Escape + "_") + "%";
}

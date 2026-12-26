using System.Text.Json;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

/// <summary>
/// "Has all of these tags" filters. Tags are one JSON-array column (CLAUDE.md §1.12), which LINQ cannot look inside, so this
/// is the one place with raw SQL: <c>"Tags" @&gt; '["a","b"]'::jsonb</c> (PostgreSQL jsonb containment: every listed tag is present). The list is a
/// parameter, never concatenated. The results are still composed with LINQ, and EF still applies the tenant and
/// soft-delete query filters on top of the raw source.
/// </summary>
internal static class TagSql
{
    /// <summary>The same normalization tags get when stored; blanks are no filter.</summary>
    public static IReadOnlyList<string> Normalize(string[]? tags) => TagRules.Normalize(tags);

    public static IQueryable<Company> CompaniesWithTags(AppDbContext db, IReadOnlyList<string> tags) =>
        db.Companies.FromSql($"SELECT * FROM \"Companies\" WHERE \"Tags\" @> {JsonSerializer.Serialize(tags)}::jsonb");

    /// <summary>At least one of the tags (<c>?|</c>), for the focus tags.</summary>
    public static IQueryable<Company> CompaniesWithAnyTag(AppDbContext db, IReadOnlyList<string> tags)
    {
        var any = tags.ToArray();
        return db.Companies.FromSql($"SELECT * FROM \"Companies\" WHERE \"Tags\" ?| {any}");
    }

    public static IQueryable<Person> PeopleWithTags(AppDbContext db, IReadOnlyList<string> tags) =>
        db.People.FromSql($"SELECT * FROM \"People\" WHERE \"Tags\" @> {JsonSerializer.Serialize(tags)}::jsonb");
}

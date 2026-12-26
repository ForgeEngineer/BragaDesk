using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace BragaDesk.Infrastructure.Persistence.Conversions;

/// <summary>
/// Tags are stored as one JSON array of strings (["roofing","juniper county"]) in a <c>jsonb</c> column. Tags are
/// always read and written as a whole with their row, so one column beats a join table; "has this tag" filters use
/// jsonb containment (<c>Repositories/TagSql</c>).
/// </summary>
public static class TagsConversion
{
    /// <summary>Marks a property as tags. Recorded in the migration snapshots, so it stays even though nothing reads it now.</summary>
    public const string Annotation = "BragaDesk:Tags";

    private static readonly ValueConverter<IReadOnlyList<string>, string> Converter = new(
        tags => Write(tags),
        json => Read(json));

    // Compares by content, so changing tags marks the row modified and snapshots never share the array.
    private static readonly ValueComparer<IReadOnlyList<string>> Comparer = new(
        (left, right) => (left ?? Array.Empty<string>()).SequenceEqual(right ?? Array.Empty<string>()),
        tags => tags.Aggregate(0, (hash, tag) => HashCode.Combine(hash, tag.GetHashCode(StringComparison.Ordinal))),
        tags => tags.ToArray());

    public static PropertyBuilder<IReadOnlyList<string>> HasTagsConversion(this PropertyBuilder<IReadOnlyList<string>> property) =>
        property
            .HasConversion(Converter, Comparer)
            .HasColumnType("jsonb")
            .HasAnnotation(Annotation, true)
            .IsRequired();

    private static string Write(IReadOnlyList<string> tags) => JsonSerializer.Serialize(tags);

    private static IReadOnlyList<string> Read(string json) =>
        string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<string[]>(json) ?? [];
}

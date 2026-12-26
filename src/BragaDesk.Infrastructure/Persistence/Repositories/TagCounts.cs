using BragaDesk.Application.Common.Tags;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

/// <summary>
/// Counts tags without raw SQL: PostgreSQL groups the rows by their whole tag list (few distinct ones: a county and a
/// segment each), and the lists are taken apart here. The query filters apply as everywhere.
/// </summary>
internal static class TagCounts
{
    public static async Task<IReadOnlyList<TagCount>> CountAsync<T>(
        IQueryable<IGrouping<IReadOnlyList<string>, T>> byTags, CancellationToken cancellationToken)
    {
        var groups = await byTags.Select(g => new { Tags = g.Key, Count = g.Count() }).ToListAsync(cancellationToken);
        return groups
            .SelectMany(g => g.Tags.Select(tag => (Tag: tag, g.Count)))
            .GroupBy(x => x.Tag, StringComparer.Ordinal)
            .Select(g => new TagCount(g.Key, g.Sum(x => x.Count)))
            .OrderByDescending(t => t.Count)
            .ThenBy(t => t.Tag, StringComparer.Ordinal)
            .ToList();
    }
}

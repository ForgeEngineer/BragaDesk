namespace BragaDesk.Domain.Common;

/// <summary>
/// Tags are free-form labels (segment, industry…). Stored normalized: trimmed, lower-case, distinct,
/// blanks dropped, first-seen order kept.
/// </summary>
public static class TagRules
{
    public const int MaxLength = 50;
    public const int MaxCount = 20;

    public static IReadOnlyList<string> Normalize(IEnumerable<string?>? tags)
    {
        if (tags is null)
        {
            return [];
        }

        var result = new List<string>();
        foreach (var raw in tags)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var tag = raw.Trim().ToLowerInvariant();
            if (tag.Length > MaxLength)
            {
                throw new DomainException($"A tag must be at most {MaxLength} characters.");
            }

            if (!result.Contains(tag, StringComparer.Ordinal))
            {
                result.Add(tag);
            }
        }

        if (result.Count > MaxCount)
        {
            throw new DomainException($"At most {MaxCount} tags are allowed.");
        }

        return result.ToArray();
    }
}

namespace BragaDesk.Application.Common.Paging;

/// <summary>
/// Paging, search and sorting for list endpoints, bound from the query string
/// (<c>?page=1&amp;pageSize=25&amp;search=&amp;sortBy=&amp;sortDescending=</c>).
/// Out-of-range values are clamped rather than rejected.
/// </summary>
public sealed record PaginationRequest
{
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 100;
    public const int MaxSearchLength = 200;

    /// <summary>Keeps <see cref="Skip"/> from overflowing.</summary>
    public const int MaxPage = int.MaxValue / MaxPageSize;

    private readonly int _page = 1;
    private readonly int _pageSize = DefaultPageSize;
    private readonly string? _search;
    private readonly string? _sortBy;

    /// <summary>1-based page number. Values below 1 become 1.</summary>
    public int Page
    {
        get => _page;
        init => _page = Math.Clamp(value, 1, MaxPage);
    }

    /// <summary>Items per page. Values below 1 use the default; values above <see cref="MaxPageSize"/> are capped.</summary>
    public int PageSize
    {
        get => _pageSize;
        init => _pageSize = value < 1 ? DefaultPageSize : Math.Min(value, MaxPageSize);
    }

    /// <summary>Free-text search, trimmed; blank becomes null.</summary>
    public string? Search
    {
        get => _search;
        init => _search = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    /// <summary>Sort field name; each query's validator lists the fields it allows. Blank becomes null.</summary>
    public string? SortBy
    {
        get => _sortBy;
        init => _sortBy = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public bool SortDescending { get; init; }

    public int Skip => (Page - 1) * PageSize;
}

using System.Text.Json.Serialization;

namespace BragaDesk.Application.Common.Paging;

/// <summary>One page of a list. Every list endpoint returns this shape.</summary>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);

    public bool HasNextPage => Page < TotalPages;

    /// <summary>
    /// Only for the order "nearest", and only when there is a starting place: how many of all of them have no distance and
    /// so come last.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? WithoutDistance { get; init; }

    public static PagedResult<T> Empty(PaginationRequest paging) => new([], paging.Page, paging.PageSize, 0);
}

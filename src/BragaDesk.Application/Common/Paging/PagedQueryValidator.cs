using FluentValidation;

namespace BragaDesk.Application.Common.Paging;

/// <summary>A list query: paging, search and sorting from the query string.</summary>
public interface IPagedQuery
{
    PaginationRequest Paging { get; }
}

/// <summary>
/// Base validator for list queries: bounds the search text and allows only the listed sort fields
/// (errors under the query-string names <c>search</c> and <c>sortBy</c>).
/// </summary>
public abstract class PagedQueryValidator<T> : AbstractValidator<T>
    where T : IPagedQuery
{
    protected PagedQueryValidator(IReadOnlySet<string> sortFields)
    {
        RuleFor(q => q.Paging).NotNull();

        RuleFor(q => q.Paging.Search)
            .MaximumLength(PaginationRequest.MaxSearchLength)
            .OverridePropertyName("search");

        RuleFor(q => q.Paging.SortBy)
            .Must(sortBy => sortBy is null || sortFields.Contains(sortBy))
            .WithMessage($"sortBy must be one of: {string.Join(", ", sortFields)}.")
            .OverridePropertyName("sortBy");
    }
}

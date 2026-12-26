using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Tags;
using BragaDesk.Application.Features.People;
using BragaDesk.Application.Features.Tasks;
using BragaDesk.Domain.Entities;

namespace BragaDesk.Application.Interfaces;

/// <summary>People of the current account (query filters scope them; other accounts' ids are not found).</summary>
public interface IPersonRepository
{
    Task<PagedResult<PersonDto>> GetPagedAsync(PersonListFilter filter, PaginationRequest paging, CancellationToken cancellationToken);

    /// <summary>Every tag on the people matching the filters and search, with how many have it, most used first.</summary>
    Task<IReadOnlyList<TagCount>> GetTagCountsAsync(PersonListFilter filter, string? search, CancellationToken cancellationToken);

    /// <summary>The person, tracked for changes; null when not found in the caller's account.</summary>
    Task<Person?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken);

    Task<int> CountOpenDealsAsync(Guid personId, CancellationToken cancellationToken);

    /// <summary>The person's earliest open task, or null.</summary>
    Task<NextStepDto?> GetNextStepAsync(Guid personId, CancellationToken cancellationToken);

    /// <summary>Whether they were ever in contact with us, or have an open deal.</summary>
    Task<bool> HasContactOrOpenDealAsync(Guid personId, CancellationToken cancellationToken);

    /// <summary>These people, by id. Ids that are not found are left out.</summary>
    Task<IReadOnlyDictionary<Guid, PersonDto>> GetDtosAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken);

    void Add(Person person);
}

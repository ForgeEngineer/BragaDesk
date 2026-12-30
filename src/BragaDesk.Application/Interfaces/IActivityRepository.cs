using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Domain.Entities;

namespace BragaDesk.Application.Interfaces;

/// <summary>Activities of the current account, always newest first.</summary>
public interface IActivityRepository
{
    Task<PagedResult<ActivityDto>> GetPagedAsync(ActivityListFilter filter, PaginationRequest paging, CancellationToken cancellationToken);

    /// <summary>Activities linked to the company, to any of its people, or to any of its deals.</summary>
    Task<PagedResult<ActivityDto>> GetCompanyTimelineAsync(Guid companyId, PaginationRequest paging, CancellationToken cancellationToken);

    Task<ActivityDto?> GetDtoAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The activity, tracked for changes; null when not found in the caller's account.</summary>
    Task<Activity?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>These activities, tracked for changes; what is not the caller's account's is left out.</summary>
    Task<IReadOnlyList<Activity>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    void Add(Activity activity);
}

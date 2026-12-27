using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Capture;
using BragaDesk.Application.Features.Deals;
using BragaDesk.Application.Features.Deals.Queries;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Application.Interfaces;

/// <summary>Deals of the current account (query filters scope them; other accounts' ids are not found).</summary>
public interface IDealRepository
{
    Task<PagedResult<DealDto>> GetPagedAsync(DealListFilter filter, PaginationRequest paging, CancellationToken cancellationToken);

    /// <summary>The board's columns for these stages. Won holds only deals won at or after <paramref name="wonSinceUtc"/>.</summary>
    Task<IReadOnlyList<DealBoardColumn>> GetBoardAsync(
        IReadOnlyList<DealStage> stages, DateTime wonSinceUtc, string? inCharge, PaginationRequest paging, CancellationToken cancellationToken);

    Task<DealDto?> GetDtoAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The deal, tracked for changes; null when not found in the caller's account.</summary>
    Task<Deal?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>The open deals with this company or this person, most recently changed first (at most 25).</summary>
    Task<IReadOnlyList<CaptureOpenDeal>> GetOpenOfAsync(Guid? companyId, Guid? personId, CancellationToken cancellationToken);

    void Add(Deal deal);
}

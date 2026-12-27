using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Deals.Queries;

/// <summary>
/// One column of the board. <see cref="Count"/> and <see cref="Total"/> cover the whole column, not only
/// <see cref="Deals"/>. <see cref="Total"/> adds only the values the user entered; <see cref="WithoutValue"/> says how many
/// deals have none.
/// </summary>
public sealed record DealBoardColumn(DealStage Stage, int Count, decimal Total, int WithoutValue, IReadOnlyList<DealDto> Deals, bool HasMore);

/// <summary>The pipeline board. Won holds only deals won in the last <see cref="WonWithinDays"/> days; Lost is not on the board.</summary>
public sealed record DealBoardDto(int WonWithinDays, IReadOnlyList<DealBoardColumn> Columns);

public static class DealBoard
{
    /// <summary>How long a won deal stays on the board.</summary>
    public const int WonWithinDays = 30;

    /// <summary>The columns, in pipeline order.</summary>
    public static readonly IReadOnlyList<DealStage> Stages =
        [DealStage.New, DealStage.Contacted, DealStage.Meeting, DealStage.ProposalSent, DealStage.Won];
}

/// <summary>
/// Every column with its count, total and first cards; with <see cref="Stage"/>, only that column. "Show more" asks for the
/// next page of one stage. Cards: the ones that expire first, then the most recently updated; won deals newest first.
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetDealBoardQuery(int Page = 1, int PageSize = PaginationRequest.DefaultPageSize, DealStage? Stage = null, string? InCharge = null)
    : IRequest<Result<DealBoardDto>>;

public sealed class GetDealBoardQueryValidator : AbstractValidator<GetDealBoardQuery>
{
    public GetDealBoardQueryValidator()
    {
        RuleFor(q => q.InCharge).Must(InChargeChoice.IsValid).WithMessage(InChargeChoice.Message);
        RuleFor(q => q.Stage)
            .Must(stage => stage is null || DealBoard.Stages.Contains(stage.Value))
            .WithMessage("{PropertyName} must be a stage on the board (New, Contacted, Meeting, ProposalSent, Won).");
    }
}

public sealed class GetDealBoardQueryHandler(IDealRepository deals, IClock clock)
    : IRequestHandler<GetDealBoardQuery, Result<DealBoardDto>>
{
    public async Task<Result<DealBoardDto>> Handle(GetDealBoardQuery request, CancellationToken cancellationToken)
    {
        IReadOnlyList<DealStage> stages = request.Stage is { } stage ? [stage] : DealBoard.Stages;
        var paging = new PaginationRequest { Page = request.Page, PageSize = request.PageSize };
        var columns = await deals.GetBoardAsync(stages, clock.UtcNow.AddDays(-DealBoard.WonWithinDays), request.InCharge, paging, cancellationToken);
        return new DealBoardDto(DealBoard.WonWithinDays, columns);
    }
}

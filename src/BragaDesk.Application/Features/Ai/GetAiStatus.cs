using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Ai;
using BragaDesk.Domain.Enums;
using MediatR;

namespace BragaDesk.Application.Features.Ai;

public enum AiState
{
    On = 1,
    Off = 2,
    NotSetUp = 3,
    DailyCapReached = 4,
    MonthlyCapReached = 5,
}

/// <param name="IsNearCap">80% of a cap is used.</param>
/// <param name="Message">Why it is not on, ready to show; null when it is.</param>
public sealed record AiStatusDto(
    AiState State, string? Message, bool IsNearCap, decimal UsedTodayUsd, decimal UsedThisMonthUsd, decimal DailyCapUsd, decimal MonthlyCapUsd)
{
    /// <summary>Not empty only in the demo: the texts "What happened?" has prepared answers for.</summary>
    public IReadOnlyList<string> Examples { get; init; } = [];
}

/// <summary>Whether the AI can be used now, and what it cost so far (the account's day and month).</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetAiStatusQuery : IRequest<Result<AiStatusDto>>;

public sealed class GetAiStatusQueryHandler(ITenantContext tenant, IAccountRepository accounts, IAiSetup setup, AccountAiMeter meter)
    : IRequestHandler<GetAiStatusQuery, Result<AiStatusDto>>
{
    public async Task<Result<AiStatusDto>> Handle(GetAiStatusQuery request, CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId || await accounts.GetAsync(accountId, cancellationToken) is not { } account)
        {
            return CrmErrors.NoAccount;
        }

        var (spend, budget) = await meter.SpendAsync(account, cancellationToken);
        var isSetUp = setup.For(AiFeature.Capture) is not null && setup.For(AiFeature.Draft) is not null;
        var (state, error) = (isSetUp, account.AiEnabled, budget) switch
        {
            (false, _, _) => (AiState.NotSetUp, AiErrors.NotSetUp),
            (_, false, _) => (AiState.Off, AiErrors.Off),
            (_, _, AiBudgetState.MonthlyCapReached) => (AiState.MonthlyCapReached, AiErrors.MonthlyCap(account.AiMonthlyCapUsd)),
            (_, _, AiBudgetState.DailyCapReached) => (AiState.DailyCapReached, AiErrors.DailyCap(account.AiDailyCapUsd)),
            _ => (AiState.On, null),
        };
        return new AiStatusDto(
            state, error?.Message, budget != AiBudgetState.Open, spend.Today, spend.ThisMonth, account.AiDailyCapUsd, account.AiMonthlyCapUsd)
        {
            Examples = setup.Examples,
        };
    }
}

using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Time;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Ai;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;

namespace BragaDesk.Application.Features.Ai;

/// <summary>An answer after our own checks: a value, or what is wrong with it.</summary>
public sealed record AiReading<T>(T? Value, IReadOnlyList<string> Problems)
    where T : class
{
    public static AiReading<T> Of(T value) => new(value, []);

    public static AiReading<T> Bad(params IReadOnlyList<string> problems) => new(null, problems);
}

/// <summary>Decides whether a call may be made, and records it.</summary>
public interface IAiMeter
{
    /// <summary>Why no call may be made now, or null.</summary>
    Task<Error?> RefusalAsync(CancellationToken cancellationToken);

    Task RecordAsync(AiFeature feature, AiModel model, AiOutcome outcome, AiTokens tokens, bool isEstimate);
}

/// <summary>
/// Every use of the AI goes through here: is it on and under the caps, ask, check the answer in our own code, let it repair a
/// bad one ONCE, record each call.
/// </summary>
public sealed class AiRunner(IStructuredModelClient client, IAiSetup setup, IAiMeter meter)
{
    private const int MaxAttempts = 2;

    /// <summary>Fewer characters per token than real text has, so an estimate is never too low.</summary>
    private const int CharactersPerToken = 2;

    /// <param name="read">Strict: turns the JSON into a value, or says what is wrong with it.</param>
    public async Task<Result<T>> AskAsync<T>(StructuredModelRequest request, Func<string, AiReading<T>> read, CancellationToken cancellationToken)
        where T : class
    {
        if (setup.For(request.Feature) is not { } model)
        {
            return AiErrors.NotSetUp;
        }

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            if (await meter.RefusalAsync(cancellationToken) is { } refusal)
            {
                return refusal;
            }

            cancellationToken.ThrowIfCancellationRequested();

            // Not cancelled with the request: a call that started is paid for, so it is always recorded.
            var reply = await client.AskAsync(model.Name, request, CancellationToken.None);
            var reading = reply is { Outcome: AiOutcome.Answered, Json: { } json } ? read(json) : null;
            var outcome = reading is { Value: null } ? AiOutcome.InvalidAnswer : reply.Outcome;
            var isEstimate = reply.Tokens is null && outcome == AiOutcome.TimedOut;
            await meter.RecordAsync(
                request.Feature, model, outcome, reply.Tokens ?? (isEstimate ? MostTokens(request) : AiTokens.None), isEstimate);

            if (reading?.Value is { } value)
            {
                return value;
            }

            if (reading is null)
            {
                return AiErrors.Failed; // the provider failed: asking again at once would only cost more waiting
            }

            request = request with { Repair = new StructuredModelRepair(reply.Json!, reading.Problems) };
        }

        return AiErrors.Unusable;
    }

    private static AiTokens MostTokens(StructuredModelRequest request)
    {
        var characters = request.Instructions.Length + request.Input.Length + request.Schema.Length + (request.Repair?.Answer.Length ?? 0);
        return new AiTokens(characters / CharactersPerToken, request.MaxOutputTokens);
    }
}

/// <summary>The account's own switch and caps, counted from the recorded calls.</summary>
public sealed class AccountAiMeter(ITenantContext tenant, IAccountRepository accounts, IAiUsageStore usage, IClock clock) : IAiMeter
{
    public async Task<Error?> RefusalAsync(CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId || await accounts.GetAsync(accountId, cancellationToken) is not { } account)
        {
            return CrmErrors.NoAccount;
        }

        if (!account.AiEnabled)
        {
            return AiErrors.Off;
        }

        return (await SpendAsync(account, cancellationToken)).State switch
        {
            AiBudgetState.MonthlyCapReached => AiErrors.MonthlyCap(account.AiMonthlyCapUsd),
            AiBudgetState.DailyCapReached => AiErrors.DailyCap(account.AiDailyCapUsd),
            _ => null,
        };
    }

    public async Task<(AiSpend Spend, AiBudgetState State)> SpendAsync(Account account, CancellationToken cancellationToken)
    {
        var today = clock.TodayIn(account.TimeZoneId);
        var spend = await usage.GetSpendAsync(
            AccountCalendar.StartOfDay(today, account.TimeZoneId),
            AccountCalendar.StartOfDay(new DateOnly(today.Year, today.Month, 1), account.TimeZoneId),
            cancellationToken);
        return (spend, AiBudget.State(spend.Today, spend.ThisMonth, account.AiDailyCapUsd, account.AiMonthlyCapUsd));
    }

    public Task RecordAsync(AiFeature feature, AiModel model, AiOutcome outcome, AiTokens tokens, bool isEstimate) =>
        usage.AddAsync(
            AiUsage.Create(tenant.AccountId!.Value, feature, model.Name, outcome, tokens, AiCost.Of(tokens, model.Prices), isEstimate, clock.UtcNow),
            CancellationToken.None);
}

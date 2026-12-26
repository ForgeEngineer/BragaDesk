namespace BragaDesk.Domain.Ai;

/// <summary>What the AI is used for.</summary>
public enum AiFeature
{
    Capture = 1,
    Draft = 2,
}

/// <summary>How one call to the AI ended.</summary>
public enum AiOutcome
{
    Answered = 1,

    /// <summary>It answered, but our checks refused the answer.</summary>
    InvalidAnswer = 2,
    Refused = 3,
    CutOff = 4,
    TimedOut = 5,
    ProviderError = 6,
}

/// <summary>Tokens of one call, as the provider reports them (<see cref="Input"/> does not include the cached ones).</summary>
public sealed record AiTokens(long Input, long Output, long CacheRead = 0, long CacheWrite = 0)
{
    public static readonly AiTokens None = new(0, 0);

    public long Prompt => Input + CacheRead + CacheWrite;
}

/// <summary>US dollars per million tokens, for prompts up to <see cref="UpToPromptTokens"/> (null = any size).</summary>
public sealed record AiPrice(long? UpToPromptTokens, decimal Input, decimal CacheWrite, decimal CacheRead, decimal Output);

public static class AiCost
{
    /// <summary>What a call cost, in US dollars. The size of the whole prompt decides the price of all its tokens.</summary>
    public static decimal Of(AiTokens tokens, IReadOnlyList<AiPrice> prices)
    {
        var price = prices.OrderBy(p => p.UpToPromptTokens ?? long.MaxValue)
            .FirstOrDefault(p => p.UpToPromptTokens is null || tokens.Prompt <= p.UpToPromptTokens)
            ?? throw new ArgumentException("No price covers a prompt of this size.", nameof(prices));
        return ((tokens.Input * price.Input) + (tokens.CacheWrite * price.CacheWrite) + (tokens.CacheRead * price.CacheRead) + (tokens.Output * price.Output)) / 1_000_000m;
    }
}

public enum AiBudgetState
{
    Open = 1,

    /// <summary>Still working, but close to a cap.</summary>
    NearCap = 2,
    DailyCapReached = 3,
    MonthlyCapReached = 4,
}

public static class AiBudget
{
    /// <summary>The share of a cap at which the owner is warned.</summary>
    public const decimal WarnAt = 0.8m;

    public static AiBudgetState State(decimal usedToday, decimal usedThisMonth, decimal dailyCap, decimal monthlyCap) =>
        usedThisMonth >= monthlyCap ? AiBudgetState.MonthlyCapReached
        : usedToday >= dailyCap ? AiBudgetState.DailyCapReached
        : usedThisMonth >= monthlyCap * WarnAt || usedToday >= dailyCap * WarnAt ? AiBudgetState.NearCap
        : AiBudgetState.Open;
}

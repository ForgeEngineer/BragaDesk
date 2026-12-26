using BragaDesk.Domain.Ai;
using BragaDesk.Domain.Common;

namespace BragaDesk.Domain.Entities;

/// <summary>One call to the AI: what for, how it ended, how big it was and what it cost. NEVER what was sent or answered.</summary>
public sealed class AiUsage : BaseEntity, IAccountOwned
{
    public const int ModelMaxLength = 100;

    private AiUsage() => Model = string.Empty;

    public Guid AccountId { get; private set; }

    public AiFeature Feature { get; private set; }

    public string Model { get; private set; }

    public AiOutcome Outcome { get; private set; }

    public bool Succeeded { get; private set; }

    public long InputTokens { get; private set; }

    public long OutputTokens { get; private set; }

    public long CacheReadTokens { get; private set; }

    public long CacheWriteTokens { get; private set; }

    /// <summary>US dollars.</summary>
    public decimal CostUsd { get; private set; }

    /// <summary>The provider never said what it used (a timeout), so tokens and cost are the most it can have been.</summary>
    public bool IsEstimate { get; private set; }

    public DateTime OccurredUtc { get; private set; }

    public static AiUsage Create(
        Guid accountId, AiFeature feature, string model, AiOutcome outcome, AiTokens tokens, decimal costUsd, bool isEstimate, DateTime occurredUtc) =>
        new()
        {
            AccountId = Guard.NotEmpty(accountId, nameof(AccountId)),
            Feature = Guard.Defined(feature, nameof(Feature)),
            Model = Guard.Text(model, nameof(Model), ModelMaxLength),
            Outcome = Guard.Defined(outcome, nameof(Outcome)),
            Succeeded = outcome == AiOutcome.Answered,
            InputTokens = tokens.Input,
            OutputTokens = tokens.Output,
            CacheReadTokens = tokens.CacheRead,
            CacheWriteTokens = tokens.CacheWrite,
            CostUsd = costUsd >= 0 ? costUsd : throw new DomainException($"{nameof(CostUsd)} must be zero or more."),
            IsEstimate = isEstimate,
            OccurredUtc = Guard.Utc(occurredUtc, nameof(OccurredUtc)),
        };
}

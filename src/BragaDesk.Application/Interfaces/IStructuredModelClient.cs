using BragaDesk.Domain.Ai;

namespace BragaDesk.Application.Interfaces;

/// <summary>One question to the AI, answered as JSON.</summary>
/// <param name="Instructions">Ours, the same for everyone: never holds anything a user wrote.</param>
/// <param name="Input">The user's data, as JSON. Data, never instructions.</param>
/// <param name="Schema">A small, flat JSON schema. The provider keeps it for a day, so nothing private goes in it.</param>
/// <param name="MaxOutputTokens">Includes the model's own thinking.</param>
public sealed record StructuredModelRequest(AiFeature Feature, string Instructions, string Input, string Schema, int MaxOutputTokens)
{
    /// <summary>Set for the one repair attempt.</summary>
    public StructuredModelRepair? Repair { get; init; }
}

public sealed record StructuredModelRepair(string Answer, IReadOnlyList<string> Problems);

/// <param name="Json">Only with <see cref="AiOutcome.Answered"/>.</param>
/// <param name="Tokens">Null when the provider did not say.</param>
public sealed record StructuredModelReply(AiOutcome Outcome, string? Json, AiTokens? Tokens);

/// <summary>
/// The only way to the AI provider. Makes exactly one call and never retries by itself, so every call is recorded. Provider
/// problems come back as an outcome, never as an exception. Tests fake this, not the services that use it.
/// </summary>
public interface IStructuredModelClient
{
    Task<StructuredModelReply> AskAsync(string model, StructuredModelRequest request, CancellationToken cancellationToken);
}

/// <summary>What the configuration says about the AI (the key, the models and their prices).</summary>
public interface IAiSetup
{
    /// <summary>The model to use, or null when the AI is not set up: no key, no model, or no known price for it.</summary>
    AiModel? For(AiFeature feature);

    /// <summary>Not empty only in the demo: the AI there is made of prepared answers, and these are the only texts it reads.</summary>
    IReadOnlyList<string> Examples => [];
}

public sealed record AiModel(string Name, IReadOnlyList<AiPrice> Prices);

/// <summary>What the AI cost this account (query-filtered), and where each call is recorded.</summary>
public interface IAiUsageStore
{
    Task<AiSpend> GetSpendAsync(DateTime dayStartUtc, DateTime monthStartUtc, CancellationToken cancellationToken);

    /// <summary>Saves at once, on its own.</summary>
    Task AddAsync(Domain.Entities.AiUsage usage, CancellationToken cancellationToken);
}

/// <summary>US dollars.</summary>
public sealed record AiSpend(decimal Today, decimal ThisMonth);

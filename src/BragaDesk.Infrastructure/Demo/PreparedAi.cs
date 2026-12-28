using System.Text.Json;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Ai;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Ai;

namespace BragaDesk.Infrastructure.Demo;

/// <summary>The examples of the demo, from <c>SeedData/demo-ai.json</c>: sentences with their answers, and texts for drafts.</summary>
public sealed record PreparedAnswers(IReadOnlyList<PreparedExample> Examples, PreparedDrafts Drafts)
{
    private static readonly Lazy<PreparedAnswers> File = new(() => DemoFiles.Read<PreparedAnswers>("demo-ai.json"));

    public static PreparedAnswers All => File.Value;
}

public sealed record PreparedExample(string Text, JsonElement Answer);

public sealed record PreparedDrafts(PreparedDraft Email, PreparedDraft LinkedIn);

public sealed record PreparedDraft(string Subject, IReadOnlyList<string> Body);

/// <summary>
/// The "AI" of the demo: answers written by us, no connection, no cost, whatever key is configured. The answers go through the
/// same checks as those of the real one.
/// </summary>
public sealed class PreparedModelClient : IStructuredModelClient
{
    public Task<StructuredModelReply> AskAsync(string model, StructuredModelRequest request, CancellationToken cancellationToken)
    {
        var input = JsonDocument.Parse(request.Input).RootElement;
        var json = request.Feature == AiFeature.Capture
            ? PreparedAnswers.All.Examples.FirstOrDefault(e => e.Text == input.GetProperty("text").GetString())?.Answer.GetRawText()
            : Draft(input.GetProperty("template"));
        return Task.FromResult(json is null
            ? new StructuredModelReply(AiOutcome.ProviderError, null, AiTokens.None)
            : new StructuredModelReply(AiOutcome.Answered, json, AiTokens.None));
    }

    /// <summary>Like a real draft it keeps {Observation} when the template has it, and uses nothing the template doesn't.</summary>
    private static string Draft(JsonElement template)
    {
        const string observation = "{Observation}";
        const string whatWeDo = "{WhatWeDo}";
        var isEmail = template.GetProperty("channel").GetString() == "email";
        var original = $"{template.GetProperty("subject").GetString()}\n{template.GetProperty("body").GetString()}";
        var draft = isEmail ? PreparedAnswers.All.Drafts.Email : PreparedAnswers.All.Drafts.LinkedIn;
        var body = draft.Body.Where(p => p != observation).ToList();
        if (original.Contains(observation, StringComparison.Ordinal))
        {
            body.Insert(1, observation);
        }

        if (!original.Contains(whatWeDo, StringComparison.Ordinal))
        {
            body = body.Select(p => p.Replace(" " + whatWeDo, string.Empty, StringComparison.Ordinal)).ToList();
        }

        return JsonSerializer.Serialize(new { subject = draft.Subject, body = string.Join("\n\n", body) });
    }
}

/// <summary>Always set up, and free. The configured key and models are not even looked at.</summary>
public sealed class PreparedAiSetup : IAiSetup
{
    private static readonly AiModel Nobody = new("prepared example", []);

    public AiModel? For(AiFeature feature) => Nobody;

    public IReadOnlyList<string> Examples { get; } = PreparedAnswers.All.Examples.Select(e => e.Text).ToList();
}

/// <summary>Only the account's own switch. Nothing is recorded: nothing was asked, and nothing was paid.</summary>
public sealed class DemoAiMeter(AccountAiMeter account) : IAiMeter
{
    public Task<Error?> RefusalAsync(CancellationToken cancellationToken) => account.RefusalAsync(cancellationToken);

    public Task RecordAsync(AiFeature feature, AiModel model, AiOutcome outcome, AiTokens tokens, bool isEstimate) => Task.CompletedTask;
}

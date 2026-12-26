using System.Collections.Concurrent;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Ai;

namespace BragaDesk.IntegrationTests;

/// <summary>The AI in tests: answers what the test says and keeps everything it was sent.</summary>
public sealed class ScriptedModel : IStructuredModelClient
{
    private readonly ConcurrentQueue<StructuredModelReply> _replies = new();

    public ConcurrentQueue<(string Model, StructuredModelRequest Request)> Calls { get; } = new();

    /// <summary>What each call uses, unless a reply says otherwise.</summary>
    public AiTokens Tokens { get; set; } = new(1_000, 200);

    /// <summary>Forgets earlier calls and replies, then answers these in order.</summary>
    public void Script(params string[] answers)
    {
        Calls.Clear();
        _replies.Clear();
        foreach (var answer in answers)
        {
            _replies.Enqueue(new StructuredModelReply(AiOutcome.Answered, answer, Tokens));
        }
    }

    public void Fail(AiOutcome outcome)
    {
        Script();
        _replies.Enqueue(new StructuredModelReply(outcome, null, null));
    }

    public Task<StructuredModelReply> AskAsync(string model, StructuredModelRequest request, CancellationToken cancellationToken)
    {
        Calls.Enqueue((model, request));
        return Task.FromResult(_replies.TryDequeue(out var reply) ? reply : throw new InvalidOperationException("The test did not expect a call to the AI."));
    }
}

using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Messages;
using BragaDesk.Application.Common.Diagnostics;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Ai;
using BragaDesk.Infrastructure.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BragaDesk.Infrastructure.Ai;

/// <summary>
/// Claude, through Anthropic's own SDK. One call per question: the SDK's retries are off, so every call is recorded and the
/// user never waits several times the timeout. Logs only codes and types, never what was sent or answered.
/// </summary>
public sealed class AnthropicModelClient(IOptions<AnthropicOptions> options, ILogger<AnthropicModelClient> logger) : IStructuredModelClient
{
    // Made at the first question, so the app starts without a key. The key is always set here: the SDK must not look for
    // another one on this computer.
    private readonly Lazy<AnthropicClient> _client = new(() => new AnthropicClient
    {
        ApiKey = options.Value.ApiKey,
        Timeout = TimeSpan.FromSeconds(Math.Clamp(options.Value.TimeoutSeconds, 1, 300)),
        MaxRetries = 0,
    });

    public async Task<StructuredModelReply> AskAsync(string model, StructuredModelRequest request, CancellationToken cancellationToken)
    {
        try
        {
            var message = await _client.Value.Messages.Create(Parameters(model, request), cancellationToken);
            var tokens = new AiTokens(
                message.Usage.InputTokens, message.Usage.OutputTokens, message.Usage.CacheReadInputTokens ?? 0, message.Usage.CacheCreationInputTokens ?? 0);

            // Only a finished answer is read. Anything else may be cut off or not follow the schema.
            var stop = message.StopReason?.Raw();
            if (stop != "end_turn")
            {
                logger.LogWarning("The AI stopped early on {Feature}: {StopReason}", request.Feature, stop);
                return new StructuredModelReply(stop switch
                {
                    "refusal" => AiOutcome.Refused,
                    "max_tokens" => AiOutcome.CutOff,
                    _ => AiOutcome.ProviderError,
                }, null, tokens);
            }

            var text = message.Content.Select(block => block.Value).OfType<TextBlock>().LastOrDefault()?.Text;
            return new StructuredModelReply(AiOutcome.Answered, text ?? string.Empty, tokens);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return TimedOut(request);
        }
        catch (AnthropicIOException ex) when (HasTimeout(ex))
        {
            return TimedOut(request);
        }
        catch (Exception ex) when (ex is AnthropicException or HttpRequestException or TimeoutException)
        {
            // The type and the HTTP status say enough; the message can quote what was sent.
            logger.LogWarning(
                "The AI provider failed on {Feature}: status {Status}, {Exception}",
                request.Feature, ex is AnthropicApiException api ? (int)api.StatusCode : 0, SafeException.Describe(ex));
            return new StructuredModelReply(AiOutcome.ProviderError, null, null);
        }
    }

    private StructuredModelReply TimedOut(StructuredModelRequest request)
    {
        logger.LogWarning("The AI did not answer in time on {Feature}", request.Feature);
        return new StructuredModelReply(AiOutcome.TimedOut, null, null);
    }

    private static bool HasTimeout(Exception? ex)
    {
        for (; ex is not null; ex = ex.InnerException)
        {
            if (ex is OperationCanceledException or TimeoutException)
            {
                return true;
            }
        }

        return false;
    }

    private static MessageCreateParams Parameters(string model, StructuredModelRequest request)
    {
        List<MessageParam> messages = [new UserMessageParam { Content = request.Input }];
        if (request.Repair is { } repair)
        {
            messages.Add(new AssistantMessageParam { Content = repair.Answer });
            messages.Add(new UserMessageParam
            {
                Content = "Our checks refused that answer:\n- " + string.Join("\n- ", repair.Problems) + "\nAnswer again, complete, with these corrected and following every rule.",
            });
        }

        return new MessageCreateParams
        {
            Model = model,
            MaxTokens = request.MaxOutputTokens,
            System = request.Instructions,
            Messages = messages,
            OutputConfig = new OutputConfig
            {
                Effort = Effort.Low,
                Format = new JsonOutputFormat { Schema = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(request.Schema)! },
            },
        };
    }
}

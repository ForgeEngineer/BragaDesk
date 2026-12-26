using System.Text.Json;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Ai;
using BragaDesk.Application.Features.Capture;
using BragaDesk.Application.Features.Templates;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Ai;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Ai;
using BragaDesk.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace BragaDesk.UnitTests.Ai;

public sealed class AiRulesTests
{
    private static AiSetup Setup(string? key = "a-key", string? capture = "claude-haiku-5-5", string? draft = "claude-sonnet-5-6", bool fake = false) =>
        new(Options.Create(new AnthropicOptions { ApiKey = key, CaptureModel = capture, DraftModel = draft }), Options.Create(new DevOptions { FakeAi = fake }));

    // ---- Cost and caps ----

    [Fact]
    public void Cost_uses_the_prices_file_and_the_size_of_the_whole_prompt()
    {
        var haiku = Setup().For(AiFeature.Capture)!.Prices;
        Assert.Equal(0.0002m, AiCost.Of(new AiTokens(1_000, 200), haiku));
        Assert.Equal((90_000 * 0.10m + 10_000 * 0.01m) / 1_000_000m, AiCost.Of(new AiTokens(90_000, 0, CacheRead: 10_000), haiku));
        Assert.Equal((90_001 * 0.50m + 10_000 * 0.05m) / 1_000_000m, AiCost.Of(new AiTokens(90_001, 0, CacheRead: 10_000), haiku)); // over 100,000 in all
        Assert.Equal(0.0125m + 0.01m, AiCost.Of(new AiTokens(0, 1_000, CacheWrite: 5_000), Setup().For(AiFeature.Draft)!.Prices));
        Assert.Equal(0m, AiCost.Of(AiTokens.None, haiku));
    }

    [Theory]
    [InlineData(0, 0, AiBudgetState.Open)]
    [InlineData(0.79, 7.99, AiBudgetState.Open)]
    [InlineData(0.80, 1, AiBudgetState.NearCap)]
    [InlineData(0.10, 8, AiBudgetState.NearCap)]
    [InlineData(1, 1, AiBudgetState.DailyCapReached)]
    [InlineData(1.01, 9, AiBudgetState.DailyCapReached)]
    [InlineData(0, 10, AiBudgetState.MonthlyCapReached)]
    [InlineData(1, 10, AiBudgetState.MonthlyCapReached)]
    public void Caps_warn_at_80_percent_and_stop_at_100(double today, double month, AiBudgetState expected) =>
        Assert.Equal(expected, AiBudget.State((decimal)today, (decimal)month, 1m, 10m));

    [Fact]
    public void A_cap_of_zero_stops_the_AI_at_once() => Assert.Equal(AiBudgetState.DailyCapReached, AiBudget.State(0, 0, 0, 10));

    // ---- Configuration ----

    [Fact]
    public void Without_a_key_a_model_or_a_known_price_the_AI_is_not_set_up()
    {
        Assert.NotNull(Setup().For(AiFeature.Draft));
        Assert.Null(Setup(key: null).For(AiFeature.Capture));
        Assert.Null(Setup(key: "CHANGE_ME").For(AiFeature.Capture));
        Assert.Null(Setup(capture: null).For(AiFeature.Capture));
        Assert.Null(Setup(capture: "some-model-nobody-priced").For(AiFeature.Capture));
        Assert.NotNull(Setup(key: null, fake: true).For(AiFeature.Capture));
    }

    // ---- Schemas: small and flat (the provider refuses or slows down on big ones) ----

    [Theory]
    [InlineData(CapturePrompt.Schema, 17, 3_000)]
    [InlineData(DraftWriter.Schema, 2, 400)]
    public void Schemas_stay_small_and_flat(string schema, int mostProperties, int mostCharacters)
    {
        Assert.InRange(schema.Length, 1, mostCharacters);
        var properties = 0;
        Walk(JsonDocument.Parse(schema).RootElement, 0);
        Assert.InRange(properties, 1, mostProperties);

        void Walk(JsonElement node, int depth)
        {
            Assert.InRange(depth, 0, 2);
            Assert.True(node.GetProperty("type").ValueKind == JsonValueKind.String, "No union or nullable types.");
            var allowed = new[] { "type", "properties", "required", "additionalProperties", "items", "enum" };
            Assert.All(node.EnumerateObject(), p => Assert.Contains(p.Name, allowed));
            if (node.GetProperty("type").GetString() == "object")
            {
                var names = node.GetProperty("properties").EnumerateObject().Select(p => p.Name).ToList();
                properties += names.Count;
                Assert.False(node.GetProperty("additionalProperties").GetBoolean());
                Assert.Equal(names, node.GetProperty("required").EnumerateArray().Select(r => r.GetString()!)); // nothing optional
                foreach (var property in node.GetProperty("properties").EnumerateObject())
                {
                    Walk(property.Value, depth + (node.TryGetProperty("items", out _) ? 1 : 0));
                }
            }
            else if (node.TryGetProperty("items", out var items))
            {
                Walk(items, depth + 1);
            }
        }
    }

    // ---- One repair, then a clear failure; every call recorded ----

    [Fact]
    public async Task A_bad_answer_is_repaired_once()
    {
        var (client, meter) = (new Scripted("no", "yes"), new Meter());
        var result = await new AiRunner(client, Setup(), meter).AskAsync(Request, Read, default);

        Assert.Equal("yes", result.Value);
        Assert.Null(client.Requests[0].Repair);
        Assert.Equal("no", client.Requests[1].Repair!.Answer);
        Assert.Equal(["Say yes."], client.Requests[1].Repair!.Problems);
        Assert.Equal([AiOutcome.InvalidAnswer, AiOutcome.Answered], meter.Recorded.Select(r => r.Outcome));
    }

    [Fact]
    public async Task Two_bad_answers_are_a_failure_and_there_is_no_third_try()
    {
        var (client, meter) = (new Scripted("no", "no", "yes"), new Meter());
        Assert.Equal(AiErrors.Unusable, (await new AiRunner(client, Setup(), meter).AskAsync(Request, Read, default)).Error);
        Assert.Equal((2, 2), (client.Requests.Count, meter.Recorded.Count));
    }

    [Fact]
    public async Task A_timeout_is_recorded_at_the_most_it_can_have_cost_and_not_tried_again()
    {
        var (client, meter) = (new Scripted((string?)null), new Meter());
        Assert.Equal(AiErrors.Failed, (await new AiRunner(client, Setup(), meter).AskAsync(Request, Read, default)).Error);
        var recorded = Assert.Single(meter.Recorded);
        Assert.Equal((AiOutcome.TimedOut, true, 1_000L), (recorded.Outcome, recorded.IsEstimate, recorded.Tokens.Output));
    }

    [Fact]
    public async Task A_refusal_of_the_meter_means_no_call_also_for_the_repair()
    {
        var client = new Scripted("no", "yes");
        Assert.Equal(AiErrors.Off, (await new AiRunner(client, Setup(), new Meter { AllowedCalls = 0 }).AskAsync(Request, Read, default)).Error);
        Assert.Empty(client.Requests);
        Assert.Equal(AiErrors.Off, (await new AiRunner(client, Setup(), new Meter { AllowedCalls = 1 }).AskAsync(Request, Read, default)).Error);
        Assert.Single(client.Requests);
        Assert.Equal(AiErrors.NotSetUp, (await new AiRunner(client, Setup(key: null), new Meter()).AskAsync(Request, Read, default)).Error);
    }

    private static readonly StructuredModelRequest Request = new(AiFeature.Capture, "i", "{}", "{}", 1_000);

    private static AiReading<string> Read(string json) => json == "yes" ? AiReading<string>.Of(json) : AiReading<string>.Bad(["Say yes."]);

    private sealed class Scripted(params string?[] answers) : IStructuredModelClient
    {
        public List<StructuredModelRequest> Requests { get; } = [];

        public Task<StructuredModelReply> AskAsync(string model, StructuredModelRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(answers[Requests.Count - 1] is { } json
                ? new StructuredModelReply(AiOutcome.Answered, json, new AiTokens(10, 5))
                : new StructuredModelReply(AiOutcome.TimedOut, null, null));
        }
    }

    private sealed class Meter : IAiMeter
    {
        public int AllowedCalls { get; init; } = int.MaxValue;

        public List<(AiOutcome Outcome, AiTokens Tokens, bool IsEstimate)> Recorded { get; } = [];

        public Task<Error?> RefusalAsync(CancellationToken cancellationToken) => Task.FromResult(Recorded.Count < AllowedCalls ? null : AiErrors.Off);

        public Task RecordAsync(AiFeature feature, AiModel model, AiOutcome outcome, AiTokens tokens, bool isEstimate)
        {
            Recorded.Add((outcome, tokens, isEstimate));
            return Task.CompletedTask;
        }
    }

    // ---- Settings ----

    [Fact]
    public void A_new_account_has_the_AI_off_and_the_default_caps()
    {
        var account = Account.Create("Co");
        Assert.Equal((false, 1m, 10m), (account.AiEnabled, account.AiDailyCapUsd, account.AiMonthlyCapUsd));
        account.UpdateAi(true, 0.5m, 20m);
        Assert.Equal((true, 0.5m, 20m), (account.AiEnabled, account.AiDailyCapUsd, account.AiMonthlyCapUsd));
        Assert.Throws<DomainException>(() => account.UpdateAi(true, 0.555m, 20m));
        Assert.Throws<DomainException>(() => account.UpdateAi(true, -1m, 20m));
        Assert.Throws<DomainException>(() => account.UpdateAi(true, 1m, 501m));
        account.SetNeverUseWords([" Synergy ", "synergy", "", "circle back"]);
        Assert.Equal(["Synergy", "circle back"], account.NeverUseWords);
    }

    // ---- Observation ----

    [Fact]
    public void The_observation_is_left_for_the_user_and_the_AI_may_not_drop_or_replace_it()
    {
        var input = new DraftInput(MessageChannel.Email, "Hi", "Hi {FirstName}\n\n{Observation}", "Mike", "Acme", null, null, []);
        static string Json(string body) => JsonSerializer.Serialize(new { subject = "Hello", body });

        Assert.NotNull(DraftWriter.Read(Json("Hi {FirstName}\n\n{Observation}\n\nThanks"), input, []).Value);
        Assert.Null(DraftWriter.Read(Json("Hi {FirstName}\n\nYour new trucks look good.\n\nThanks"), input, []).Value);
        Assert.Null(DraftWriter.Read(Json("{Observation} {Observation}"), input, []).Value);
        Assert.Null(DraftWriter.Read(Json("Hi {FirstName} {Observation}"), input with { TemplateBody = "Hi" }, []).Value);
        Assert.Null(DraftWriter.Read(Json("Hi {Name}"), input with { TemplateBody = "Hi" }, []).Value);
    }
}

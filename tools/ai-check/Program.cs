using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using BragaDesk.AiCheck;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Ai;
using BragaDesk.Application.Features.Capture;
using BragaDesk.Application.Features.Templates;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Ai;
using BragaDesk.Infrastructure.Ai;
using BragaDesk.Infrastructure.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

// Started by tools/ai-check.ps1. Exit code: 0 all as expected (or not started), 1 something differs, 2 could not run.
Console.OutputEncoding = Encoding.UTF8;
CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var pretend = args.Contains("--pretend"); // perfect answers from Cases.cs: checks this tool and the expectations, sends nothing
var repeatAt = Array.IndexOf(args, "--repeat");
var repeat = repeatAt >= 0 && repeatAt + 1 < args.Length && int.TryParse(args[repeatAt + 1], out var times) ? Math.Clamp(times, 1, 5) : 1;

var settings = new AnthropicOptions
{
    ApiKey = pretend ? "not-a-key" : Environment.GetEnvironmentVariable("Anthropic__ApiKey"),
    CaptureModel = Environment.GetEnvironmentVariable("Anthropic__CaptureModel"),
    DraftModel = Environment.GetEnvironmentVariable("Anthropic__DraftModel"),
};
var setup = new AiSetup(Options.Create(settings), Options.Create(new DevOptions()));
if (setup.For(AiFeature.Capture) is not { } captureModel || setup.For(AiFeature.Draft) is not { } draftModel)
{
    Console.WriteLine(AiSetup.HasKey(settings)
        ? "Anthropic__CaptureModel or Anthropic__DraftModel is missing, or has no price in seed/ai/prices.json."
        : "There is no Anthropic key. Set Anthropic__ApiKey in launchSettings.json.");
    return 2;
}

// ---- What it will cost

var requests = Enumerable.Repeat(Cases.Captures, repeat).SelectMany(all => all).Select(c => (Model: captureModel, Request: CaptureReader.Request(c.Text), Answer: 500))
    .Concat(Cases.Drafts.Select(d => (Model: draftModel, Request: DraftWriter.Request(d.Input, d.NeverUse), Answer: 1_200)))
    .ToList();
var estimate = requests.Sum(r => AiCost.Of(new AiTokens(Characters(r.Request) / 3, r.Answer), r.Model.Prices));
var most = requests.Sum(r => AiCost.Of(new AiTokens(Characters(r.Request), r.Request.MaxOutputTokens), r.Model.Prices)) * 2;
Console.WriteLine($"{Cases.Captures.Length} capture texts{(repeat > 1 ? $", {repeat} times each," : "")} with {captureModel.Name}, {Cases.Drafts.Length} drafts with {draftModel.Name}. All names are made up; no database.");
Console.WriteLine($"Estimated cost: about ${estimate:0.000}. It stops by itself at ${most:0.00}.{(pretend ? " PRETEND: nothing is sent, nothing is spent." : "")}");
Console.Write("Start? (Y/N) ");
if (Console.ReadLine()?.Trim().ToUpperInvariant() is not ("Y" or "YES"))
{
    Console.WriteLine("Nothing was sent.");
    return 0;
}

// ---- Asking

var meter = new Meter(most);
IStructuredModelClient client = pretend ? new PerfectModel() : new AnthropicModelClient(Options.Create(settings), new ProblemLogger());
var clock = Stopwatch.StartNew();
var results = new List<Outcome>();

// The first one alone: with a wrong key there is no point in asking the rest.
using var slots = new SemaphoreSlim(4);
Show(await CaptureAsync(Cases.Captures[0], 1));
if (meter.Calls.All(c => c.Outcome == AiOutcome.ProviderError))
{
    Console.WriteLine("The AI provider refused the first question, so the rest was not asked. Status 401: the key is wrong. 400 or 403: look at the account's credit and access.");
    return 2;
}

var rest = Cases.Captures.Skip(1).Select((c, i) => CaptureAsync(c, i + 2))
    .Concat(Cases.Drafts.Select((d, i) => InSlot(() => DraftAsync(d, Cases.Captures.Length + i + 1))))
    .ToList();
foreach (var task in rest)
{
    Show(await task);
}

var passed = results.Count(r => r.Passed);
var calls = meter.Calls.ToList();
var asked = Cases.Captures.Length * repeat + Cases.Drafts.Length;
Console.WriteLine();
Console.WriteLine($"{passed} of {results.Count} as expected{(repeat > 1 ? " in every run" : "")}. {calls.Count} calls ({Math.Max(0, calls.Count - asked)} repairs), {clock.Elapsed.TotalSeconds:0} seconds, ${calls.Sum(c => c.Cost):0.0000} in total.");
Console.WriteLine($"Capture: ${calls.Where(c => c.Feature == AiFeature.Capture).Sum(c => c.Cost):0.0000}. Drafts: ${calls.Where(c => c.Feature == AiFeature.Draft).Sum(c => c.Cost):0.0000}. Read the drafts yourself: the checks see numbers and forbidden words, not tone.");
Console.WriteLine();
Console.WriteLine("Summary (number of texts, then which):");
foreach (var (kind, label) in new[]
{
    (Mistake.Money, "Money mistakes"), (Mistake.DoNotContact, "Do-not-contact mistakes"), (Mistake.Direction, "Direction mistakes"), (Mistake.Other, "Other mistakes"),
})
{
    var texts = results.Where(r => r.Mistakes.Contains(kind)).Select(r => r.Number).ToList();
    Console.WriteLine($"  {label + ":",-25} {texts.Count}{(texts.Count > 0 ? $"  ({string.Join(", ", texts)})" : "")}");
}

if (repeat > 1)
{
    var changed = results.Where(r => r.Changed.Count > 0).ToList();
    Console.WriteLine($"  {"Changed between runs:",-25} {changed.Count}{(changed.Count > 0 ? $"  ({string.Join("; ", changed.Select(r => $"{r.Number}: {string.Join(", ", r.Changed)}"))})" : "")}");
}

return passed == results.Count ? 0 : 1;

static int Characters(StructuredModelRequest r) => r.Instructions.Length + r.Input.Length + r.Schema.Length;

void Show(Outcome result)
{
    results.Add(result);
    Console.WriteLine();
    Console.WriteLine(result.Text);
}

async Task<T> InSlot<T>(Func<Task<T>> ask)
{
    await slots.WaitAsync();
    try
    {
        return await ask();
    }
    finally
    {
        slots.Release();
    }
}

async Task<Outcome> CaptureAsync(CaptureCase test, int number)
{
    var timer = Stopwatch.StartNew();
    var expected = CaptureReader.Read(test.Ideal.Json(), test.Text, Cases.Today);
    if (expected.Value is null)
    {
        return new Outcome(number, false, $"FAIL {number}. The expected answer itself is wrong: {string.Join("; ", expected.Problems)}", [Mistake.Other], []);
    }

    var runs = await Task.WhenAll(Enumerable.Range(0, repeat).Select(_ => InSlot(async () =>
    {
        var keeper = new LastAnswer(client);
        var answer = await new CaptureReader(new AiRunner(keeper, setup, meter)).ReadAsync(test.Text, Cases.Today, CancellationToken.None);
        return (Answer: answer, Raw: keeper.Json, Fields: answer.IsSuccess ? Scoring.Compare(expected.Value, answer.Value, test.Free) : []);
    })));

    var text = new StringBuilder();
    var mistakes = new HashSet<Mistake>();
    var shown = new Dictionary<string, (string Runs, string Block)>();
    var right = 0;
    for (var run = 0; run < runs.Length; run++)
    {
        var (answer, raw, fields) = runs[run];
        var block = new StringBuilder();
        if (answer.IsFailure)
        {
            mistakes.Add(Mistake.Other);
            block.AppendLine($"   no answer: {answer.Error!.Message}");
        }
        else
        {
            var wrong = fields.Where(f => f.Mistake is not null).ToList();
            mistakes.UnionWith(wrong.Select(f => f.Mistake!.Value));
            right += wrong.Count == 0 ? 1 : 0;
            foreach (var f in fields.Where(f => !f.IsSame || f.Expected.Length > 0))
            {
                block.AppendLine($"   {(f.IsSame ? "  " : f.Mistake is null ? " ~" : "X ")} {f.Name,-10} expected: {Or(f.Expected),-32} actual: {Or(f.Actual)}");
            }

            block.AppendLine($"      titles: {Or(string.Join("; ", answer.Value.Tasks.Select(t => t.Title).Append(answer.Value.Deal?.Title).Where(t => !string.IsNullOrEmpty(t))))}");
            if (wrong.Count > 0)
            {
                // Tells an answer that was wrong from one that our own code changed or refused.
                block.AppendLine($"      the AI's own words: {raw}");
            }
        }

        // Runs with the same result are shown once.
        var result = block.ToString();
        var key = answer.IsFailure ? result : string.Join('|', fields.Select(f => f.Actual.ToLowerInvariant()));
        shown[key] = shown.TryGetValue(key, out var same) ? ($"{same.Runs}, {run + 1}", same.Block) : ($"{run + 1}", result);
    }

    foreach (var (which, block) in shown.Values)
    {
        text.Append(shown.Count > 1 ? $"   run {which}:\n" : "").Append(block);
    }

    var changed = runs.All(r => r.Answer.IsSuccess) ? Scoring.Changed(runs.Select(r => r.Fields).ToList())
        : runs.Any(r => r.Answer.IsSuccess) ? ["no answer in some runs"] : [];
    var passed = right == repeat;
    var often = repeat > 1 ? $" [{right} of {repeat} runs{(changed.Count > 0 ? $"; CHANGED: {string.Join(", ", changed)}" : "")}]" : "";
    return new Outcome(number, passed, $"{(passed ? "PASS" : "FAIL")} {number}.{often} {test.Text.ReplaceLineEndings(" ")} ({timer.Elapsed.TotalSeconds:0.0} s)\n{text.ToString().TrimEnd()}", mistakes, changed);
}

async Task<Outcome> DraftAsync(DraftCase test, int number)
{
    var timer = Stopwatch.StartNew();
    var answer = await new DraftWriter(new AiRunner(client, setup, meter)).WriteAsync(test.Input, test.NeverUse, CancellationToken.None);
    var actual = answer.IsSuccess ? $"{(answer.Value.Subject is { } subject ? $"Subject: {subject}\n" : "")}{answer.Value.Body}" : $"no draft (the app shows the plain template): {answer.Error!.Message}";
    return new Outcome(number, answer.IsSuccess, $"{(answer.IsSuccess ? "PASS" : "FAIL")} {number}. Draft: {test.Name} ({timer.Elapsed.TotalSeconds:0.0} s)\n      expected: a draft that passes the app's checks. Actual:\n      | {actual.ReplaceLineEndings("\n      | ")}", answer.IsSuccess ? [] : [Mistake.Other], []);
}

static string Or(string text) => text.Length == 0 ? "(nothing)" : text;

internal sealed record Outcome(int Number, bool Passed, string Text, IReadOnlyCollection<Mistake> Mistakes, IReadOnlyList<string> Changed);

/// <summary>Keeps what the AI answered, before our own checks. The texts are made up, so it may be shown.</summary>
internal sealed class LastAnswer(IStructuredModelClient inner) : IStructuredModelClient
{
    public string Json { get; private set; } = "(nothing)";

    public async Task<StructuredModelReply> AskAsync(string model, StructuredModelRequest request, CancellationToken cancellationToken)
    {
        var reply = await inner.AskAsync(model, request, cancellationToken);
        Json = reply.Json ?? Json;
        return reply;
    }
}

/// <summary>Adds up the cost, and stops at the amount shown before starting. Up to 4 calls already running may still end after it.</summary>
internal sealed class Meter(decimal most) : IAiMeter
{
    public ConcurrentQueue<(AiFeature Feature, AiOutcome Outcome, decimal Cost)> Calls { get; } = new();

    public Task<Error?> RefusalAsync(CancellationToken cancellationToken) =>
        Task.FromResult(Calls.Sum(c => c.Cost) >= most ? AiErrors.DailyCap(most) : null);

    public Task RecordAsync(AiFeature feature, AiModel model, AiOutcome outcome, AiTokens tokens, bool isEstimate)
    {
        Calls.Enqueue((feature, outcome, AiCost.Of(tokens, model.Prices)));
        return Task.CompletedTask;
    }
}

internal sealed class PerfectModel : IStructuredModelClient
{
    private readonly Dictionary<string, string> _answers = Cases.Captures.ToDictionary(c => CaptureReader.Request(c.Text).Input, c => c.Ideal.Json())
        .Concat(Cases.Drafts.ToDictionary(d => DraftWriter.Request(d.Input, d.NeverUse).Input, d => d.Ideal)).ToDictionary();

    public Task<StructuredModelReply> AskAsync(string model, StructuredModelRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(new StructuredModelReply(AiOutcome.Answered, _answers[request.Input], AiTokens.None));
}

/// <summary>Shows why the provider refused: status and exception type, never the key or what was sent.</summary>
internal sealed class ProblemLogger : ILogger<AnthropicModelClient>
{
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Console.WriteLine($"   {formatter(state, null).Split('\n')[0].TrimEnd()}");
}

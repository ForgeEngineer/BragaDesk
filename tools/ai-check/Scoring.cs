using System.Globalization;
using BragaDesk.Application.Features.Capture;
using BragaDesk.Domain.Enums;

namespace BragaDesk.AiCheck;

internal enum Mistake
{
    Money,
    DoNotContact,
    Direction,
    Other,
}

/// <param name="Mistake">Null when the answer is fine (also when it only differs where more than one answer is).</param>
internal sealed record FieldResult(string Name, string Expected, string Actual, bool IsSame, Mistake? Mistake);

/// <summary>What counts as a mistake. Compares what the app would show: our own checks have run on both answers.</summary>
internal static class Scoring
{
    public static IReadOnlyList<FieldResult> Compare(CaptureReading expected, CaptureReading actual, IReadOnlyCollection<string> free)
    {
        // About more than one customer: the app proposes nothing, so nothing else is compared.
        var (wants, gets) = (Fields(expected), Fields(actual));
        return wants.Keys.Union(gets.Keys).Select(name =>
        {
            var (want, got) = (wants.GetValueOrDefault(name, ""), gets.GetValueOrDefault(name, ""));
            var isSame = string.Equals(want, got, StringComparison.OrdinalIgnoreCase);
            return new FieldResult(name, want, got, isSame, isSame || IsFine(name, expected, actual, free) ? null : KindOf(name));
        }).ToList();
    }

    private static bool IsFine(string name, CaptureReading expected, CaptureReading actual, IReadOnlyCollection<string> free) => name switch
    {
        "value" or "stop" => false,

        // Internal where there was contact: no follow-up would ever be due.
        "direction" when expected.Direction != ActivityDirection.Internal && actual.Direction == ActivityDirection.Internal => false,

        // Any stage a new deal can start in: the app has already dropped one the text doesn't support. Never Won or Lost.
        "stage" when actual.Deal is { IsUpdate: false } => actual.Deal.Stage is not (DealStage.Won or DealStage.Lost),
        _ => free.Contains(name),
    };

    private static Mistake KindOf(string name) => name switch
    {
        "value" => Mistake.Money,
        "stop" => Mistake.DoNotContact,
        "direction" => Mistake.Direction,
        _ => Mistake.Other,
    };

    private static Dictionary<string, string> Fields(CaptureReading r)
    {
        static string Day(WrittenDay day) => day.On?.ToString("ddd MMM d", CultureInfo.InvariantCulture) ?? (day.Words is null ? "" : "asks me");
        if (r.OtherCustomers.Count > 0)
        {
            return new() { ["customers"] = "more than one" };
        }

        return new()
        {
            ["customers"] = "",
            ["person"] = r.PersonName ?? "",
            ["company"] = r.CompanyName ?? "",
            ["type"] = r.Type.ToString(),
            ["direction"] = r.Direction.ToString(),
            ["when"] = Day(r.When),
            ["tasks"] = string.Join(", ", r.Tasks.Select(t => Day(t.Due) is { Length: > 0 } day ? day : "no date").Order()),
            ["deal"] = r.Deal is null ? "" : r.Deal.IsUpdate ? "change" : "new",
            ["value"] = r.Deal?.Value is { } value ? Money(value) : r.AskValue is { } ask ? $"asks: is it {Money(ask)}?" : "",
            ["stage"] = r.Deal?.Stage?.ToString() ?? "",
            ["expires"] = r.Deal is null ? "" : Day(r.Deal.Expires),
            ["phone"] = r.Phone ?? "",
            ["email"] = r.Email ?? "",
            ["stop"] = r.AsksNoContact ? "do not contact" : "",
        };
    }

    private static string Money(decimal value) => value.ToString("$#,0.##", CultureInfo.InvariantCulture);

    /// <summary>The fields that did not come back the same in every run.</summary>
    public static IReadOnlyList<string> Changed(IReadOnlyList<IReadOnlyList<FieldResult>> runs) =>
        runs.SelectMany(run => run).GroupBy(f => f.Name)
            .Where(g => g.Count() < runs.Count || g.Select(f => f.Actual.ToLowerInvariant()).Distinct().Count() > 1)
            .Select(g => g.Key).ToList();
}

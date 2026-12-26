using System.Text.Json;
using System.Text.RegularExpressions;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Ai;

namespace BragaDesk.Infrastructure.DevFakes;

/// <summary>
/// A made-up AI for development and the end-to-end tests: a few patterns, no network. Debug builds only. Words in the text
/// make it misbehave: "[ai down]" fails, "[ai confused]" answers nonsense, "[ai invents]" adds a price nobody gave,
/// "[ai forgets]" leaves out the one that was given.
/// </summary>
public sealed partial class FakeModelClient : IStructuredModelClient
{
    private const string Name = @"[A-Z][\w'’-]+(?: (?:&|[A-Z][\w'’-]+))*";
    private const string DayWords = @"(?:today|tomorrow|next week|(?:next |this )?(?:monday|tuesday|wednesday|thursday|friday|saturday|sunday)|in \w+ (?:days|weeks)|soon)";

    [GeneratedRegex(@"\b(?i:talked to|talked with|spoke with|spoke to|met with|met|called|emailed|visited|call from|email from) (?<name>" + Name + ")")]
    private static partial Regex Person();

    [GeneratedRegex(@"\b(?:at|from) (?<name>" + Name + ")")]
    private static partial Regex Company();

    [GeneratedRegex(@"\bthen (?:talked to|called|met) (?<name>" + Name + ")(?: at (?<company>" + Name + "))?")]
    private static partial Regex Other();

    [GeneratedRegex(@"\b(?i:quote by) (?<due>(?i:" + DayWords + "))")]
    private static partial Regex Quote();

    [GeneratedRegex(@"\b(?i:call (?:him|her|them) (?:back )?)(?<due>(?i:" + DayWords + "))")]
    private static partial Regex CallBack();

    [GeneratedRegex(@"\b(?i:wants|needs) (?:a |an |the )?(?<job>(?!quote)[a-z]+ [a-z]+)")]
    private static partial Regex Job();

    [GeneratedRegex(@"\$\s?[\d,.]+k?|\b\d[\d,.]*k\b")]
    private static partial Regex Money();

    [GeneratedRegex(@"\b\d{3}-\d{3}-\d{4}\b|\b\d{3}-\d{4}\b")]
    private static partial Regex Phone();

    [GeneratedRegex(@"[\w.+-]+@[\w-]+\.[\w.-]*\w")]
    private static partial Regex Email();

    [GeneratedRegex(@"\b(?i:yesterday|today|last (?:monday|tuesday|wednesday|thursday|friday))\b")]
    private static partial Regex When();

    [GeneratedRegex(@"(?i)\b(?:stop (?:emailing|calling|writing)|don't contact|do not contact|take \w+ off)\b")]
    private static partial Regex Stop();

    public Task<StructuredModelReply> AskAsync(string model, StructuredModelRequest request, CancellationToken cancellationToken)
    {
        var tokens = new AiTokens(1_800, 350);
        if (request.Input.Contains("[ai down]", StringComparison.Ordinal))
        {
            return Task.FromResult(new StructuredModelReply(AiOutcome.ProviderError, null, null));
        }

        var json = request.Input.Contains("[ai confused]", StringComparison.Ordinal) ? "Sorry?"
            : request.Feature == AiFeature.Capture ? Capture(request.Input)
            : Draft(request.Input);
        return Task.FromResult(new StructuredModelReply(AiOutcome.Answered, json, tokens));
    }

    private static string Capture(string input)
    {
        var text = JsonDocument.Parse(input).RootElement.GetProperty("text").GetString()!;
        var person = Of(Person(), text, "name");
        var company = Company().Matches(text).Select(m => m.Groups["name"].Value).FirstOrDefault(c => c != person) ?? string.Empty; // "email from Mike"
        var other = Other().Match(text);
        var quote = Quote().Match(text);
        var back = CallBack().Match(text);
        var job = Of(Job(), text, "job");
        var money = Money().Match(text).Value.TrimEnd('.', ',');
        var lower = text.ToLowerInvariant();
        var forgets = lower.Contains("[ai forgets]");
        var tasks = new List<object>();
        if (quote.Success)
        {
            tasks.Add(new { title = "Send quote", dueWords = $"by {quote.Groups["due"].Value}" });
        }

        if (back.Success)
        {
            tasks.Add(new { title = "Call back", dueWords = back.Groups["due"].Value });
        }

        return JsonSerializer.Serialize(new
        {
            personName = person,
            companyName = company,
            otherCustomers = other.Success ? new[] { other.Groups["company"].Success ? other.Groups["company"].Value : other.Groups["name"].Value } : [],
            activityType = lower.Contains("email") ? "email" : lower.Contains("met ") || lower.Contains("visited") ? "meeting" : person.Length > 0 || lower.Contains("call") ? "call" : "note",
            direction = lower.Contains("call from") || lower.Contains("email from") || Stop().IsMatch(text) ? "inbound" : person.Length > 0 || lower.Contains("call") ? "outbound" : "internal",
            whenWords = When().Match(text).Value,
            tasks,
            dealAction = lower.Contains("accepted the quote") || lower.Contains("budget went") ? "update" : job.Length > 0 || (money.Length > 0 && !forgets) ? "new" : "none",
            dealTitle = job.Length > 0 ? char.ToUpperInvariant(job[0]) + job[1..] : string.Empty,
            dealValueWords = Invents(input) ? "$9,999" : forgets ? string.Empty : money,
            dealStage = lower.Contains("accepted the quote") ? "won" : "none",
            quoteExpiryWords = string.Empty,
            newPhone = Phone().Match(text).Value,
            newEmail = Email().Match(text).Value,
            asksNoContact = Stop().IsMatch(text),
        });
    }

    private static string Draft(string input)
    {
        var root = JsonDocument.Parse(input).RootElement;
        var template = root.GetProperty("template");
        var instruction = root.GetProperty("instruction").GetString()!;
        var isEmail = template.GetProperty("channel").GetString() == "email";
        var hasObservation = template.GetRawText().Contains("{Observation}", StringComparison.Ordinal);
        string?[] parts =
        [
            "Hi {FirstName},",
            hasObservation ? "{Observation}" : null,
            instruction.Length > 0 ? $"One more thing: {instruction.TrimEnd('.')}." : null,
            Invents(input) ? "It would cost $9,999." : null,
            "Would you have time for a short call?",
            "Thank you,\n{MyName}",
        ];
        return JsonSerializer.Serialize(new { subject = isEmail ? "A short note for {Company}" : string.Empty, body = string.Join("\n\n", parts.Where(p => p is not null)) });
    }

    private static bool Invents(string input) => input.Contains("[ai invents]", StringComparison.Ordinal);

    private static string Of(Regex pattern, string text, string group) => pattern.Match(text).Groups[group].Value;
}

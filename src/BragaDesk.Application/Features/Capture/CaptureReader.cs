using System.Text.Json;
using System.Text.RegularExpressions;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Ai;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Ai;
using BragaDesk.Domain.Capture;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Application.Features.Capture;

/// <summary>A day somebody wrote. <see cref="On"/> is null with <see cref="Words"/> set when the words are not one clear day: ask.</summary>
public sealed record WrittenDay(DateOnly? On, string? Words)
{
    public static readonly WrittenDay None = new(null, null);
}

public sealed record ReadTask(string Title, WrittenDay Due);

/// <param name="IsUpdate">The text changes a deal that already exists.</param>
/// <param name="ValueWords">Set when an amount was meant but is not one clear amount of the text: ask.</param>
/// <param name="Stage">Null when the text doesn't say.</param>
public sealed record ReadDeal(bool IsUpdate, string Title, decimal? Value, string? ValueWords, DealStage? Stage, WrittenDay Expires);

/// <summary>What a text says, after our own checks. Names are as written: who they are is found by <see cref="ContactMatcher"/>.</summary>
/// <param name="AskValue">The only amount in the text, when the AI did not say it is the deal's value: ask, never assume.</param>
/// <param name="When"><see cref="WrittenDay.None"/> when the text doesn't say: it was just now.</param>
public sealed record CaptureReading(
    string? PersonName,
    string? CompanyName,
    IReadOnlyList<string> OtherCustomers,
    ActivityType Type,
    ActivityDirection Direction,
    WrittenDay When,
    IReadOnlyList<ReadTask> Tasks,
    ReadDeal? Deal,
    string? Phone,
    string? Email,
    bool AsksNoContact,
    decimal? AskValue);

/// <summary>
/// Text in, checked reading out. The AI only says which words of the text mean what; code turns the words into days and
/// amounts, drops anything that is not really in the text, and corrects what the text itself shows to be wrong (§9 of CLAUDE.md). Used by the app and by tools/ai-check.
/// </summary>
public sealed partial class CaptureReader(AiRunner ai)
{
    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();

    /// <summary>All the AI gets: the text, as JSON, so nothing in it can pose as anything else.</summary>
    public static StructuredModelRequest Request(string text) =>
        new(AiFeature.Capture, CapturePrompt.Instructions, JsonSerializer.Serialize(new { text }), CapturePrompt.Schema, CapturePrompt.MaxOutputTokens);

    public Task<Result<CaptureReading>> ReadAsync(string text, DateOnly today, CancellationToken cancellationToken) =>
        ai.AskAsync(Request(text), json => Read(json, text, today), cancellationToken);

    public static AiReading<CaptureReading> Read(string json, string text, DateOnly today)
    {
        if (StrictJson.Parse(json) is not { } answer)
        {
            return AiReading<CaptureReading>.Bad(["The answer is not a JSON object."]);
        }

        var person = Name(answer.Text("personName", Person.NameMaxLength), text);
        var company = Name(answer.Text("companyName", Company.NameMaxLength), text);
        var others = answer.Texts("otherCustomers", 20, Company.NameMaxLength)
            .Where(o => Verbatim.HasName(text, o) && !IsColleague(o) && !Same(o, person) && !Same(o, company))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var saidType = (ActivityType)(answer.OneOf("activityType", CapturePrompt.Types) + 1);
        var saidDirection = (ActivityDirection)(answer.OneOf("direction", CapturePrompt.Directions) + 1);
        var when = Day(answer.Text("whenWords", 200), text, today, DateDirection.Past);
        var tasks = answer.Objects("tasks", CapturePrompt.MaxTasks, t =>
            new ReadTask(Title(t.Text("title", TaskItem.TitleMaxLength), "title", text, answer), Day(t.Text("dueWords", 200), text, today, DateDirection.Future)));
        var action = answer.OneOf("dealAction", CapturePrompt.DealActions);
        var dealTitle = Title(answer.Text("dealTitle", Deal.TitleMaxLength), "dealTitle", text, answer);
        var valueWords = answer.Text("dealValueWords", 200);
        var saidStage = answer.OneOf("dealStage", CapturePrompt.Stages);
        var expires = Day(answer.Text("quoteExpiryWords", 200), text, today, DateDirection.Future);
        var phone = Verbatim.Phone(text, answer.Text("newPhone", 200));
        var email = Verbatim.Email(text, answer.Text("newEmail", 1000));
        var asksNoContact = answer.Flag("asksNoContact");
        answer.Done();

        if (tasks.Any(t => t.Title.Length == 0))
        {
            answer.Problems.Add("Every task needs a title.");
        }

        if (answer.Problems.Count > 0)
        {
            return AiReading<CaptureReading>.Bad(answer.Problems);
        }

        var (type, direction) = Contact(saidType, saidDirection, asksNoContact, text);
        var notNow = asksNoContact ? null : AnswerWords.NotNow(text);
        if (notNow is not null && tasks.Count == 0)
        {
            tasks = [new ReadTask(FollowUpTitle, new WrittenDay(null, notNow))]; // no day: the user is asked
        }

        // The address in the "From:" line is the sender's, whatever else the email mentions.
        var sender = direction == ActivityDirection.Inbound ? Verbatim.Email(text, Verbatim.Sender(text)) : null;
        email = sender ?? email;
        var deal = DealOf(action, dealTitle, valueWords, saidStage == 0 ? null : (DealStage)saidStage, expires, notNow is not null, text);
        var askValue = deal?.Value is null && MoneyWords.OnlyPrice(text) is { } only && only <= Deal.MaxValue ? only : (decimal?)null;
        return AiReading<CaptureReading>.Of(new CaptureReading(
            person,
            company,
            others,
            type,
            direction,
            when,
            tasks,
            askValue is null ? deal : deal is null ? null : deal with { ValueWords = null },
            phone is { Length: <= FieldLengths.Phone } ? phone : null,
            email is { Length: <= FieldLengths.Email } ? email : null,
            asksNoContact,
            askValue));
    }

    /// <summary>Content of a task the app adds, not the AI: "not now" means "ask again".</summary>
    private const string FollowUpTitle = "Follow up";

    // The verbs of the text win over the AI when they are clear. Internal is only for a text that tells of no contact.
    private static (ActivityType, ActivityDirection) Contact(ActivityType type, ActivityDirection direction, bool asksNoContact, string text)
    {
        var evidence = ContactWords.Read(text);
        var first = evidence.First ?? (asksNoContact ? ActivityDirection.Inbound : null);
        if (type == ActivityType.Note)
        {
            return first is { } side ? (ContactWords.Kind(text), side) : (type, ActivityDirection.Internal);
        }

        var said = direction == ActivityDirection.Internal ? first ?? ActivityDirection.Outbound : direction;
        return (type, evidence.Only ?? said);
    }

    private static ReadDeal? DealOf(int action, string title, string valueWords, DealStage? stage, WrittenDay expires, bool isNotNow, string text)
    {
        var isUpdate = action == 2;
        var value = MoneyWords.Read(valueWords, text) is { } amount && amount <= Deal.MaxValue ? amount : (decimal?)null;
        var askWords = value is null && !MoneyWords.IsPartOnly(valueWords, text) ? InText(valueWords, text) : null;
        if ((stage == DealStage.Lost && isNotNow) || (stage is { } start && !isUpdate && !AnswerWords.CanStartIn(start, text)))
        {
            stage = null;
        }

        // A change that changes nothing is not a change.
        var says = value is not null || askWords is not null || expires.Words is not null || expires.On is not null;
        return action == 1 || says || (isUpdate && stage is not null) ? new ReadDeal(isUpdate, title, value, askWords, stage, expires) : null;
    }

    private static string? Name(string name, string text) => Verbatim.HasName(text, name) && !IsColleague(name) ? name : null;

    // The words that stand for a teammate's name are nobody's name.
    private static bool IsColleague(string name) => TeammateNames.Instead.EndsWith(name, StringComparison.OrdinalIgnoreCase);

    private static string? InText(string words, string text) => Verbatim.HasWords(text, words) ? words : null;

    private static bool Same(string name, string? other) => other is not null && name.Equals(other, StringComparison.OrdinalIgnoreCase);

    // Words that are not in the text are not the user's: the day stays empty.
    private static WrittenDay Day(string words, string text, DateOnly today, DateDirection direction) =>
        !Verbatim.HasWords(text, words) ? WrittenDay.None : DateWords.Resolve(words, today, direction) is { } day ? new WrittenDay(day, null) : new WrittenDay(null, words);

    // A title is the AI's wording, but a number in it must still be one the user wrote.
    private static string Title(string title, string name, string text, StrictJson answer)
    {
        var written = Digits().Matches(text).Select(m => m.Value).ToHashSet(StringComparer.Ordinal);
        if (Digits().Matches(title).Any(m => !written.Contains(m.Value)))
        {
            answer.Problems.Add($"{name} has a number that is not in the text.");
        }

        return title;
    }
}

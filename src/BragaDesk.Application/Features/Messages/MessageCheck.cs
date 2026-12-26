using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Templates;
using BragaDesk.Domain.Email;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Messages;

namespace BragaDesk.Application.Features.Messages;

/// <summary>What the user already answered about this one message.</summary>
/// <param name="ObservationAgain">"Use it again": the observation went out before.</param>
/// <param name="WordsAnyway">"Send anyway", although a word they avoid is in it.</param>
/// <param name="AskedBefore">Only for "Send again" of the very same message: nothing is asked twice.</param>
public sealed record MessageAnswers(bool ObservationAgain = false, bool WordsAnyway = false, bool AskedBefore = false);

/// <summary>The rules every message passes before it is sent, copied or opened, whatever the screen showed.</summary>
public static class MessageCheck
{
    /// <summary>Why it can't go out as it is, or null. Everything that is missing is named at once.</summary>
    public static Error? Refuse(MessageContact to, bool isEmail, string? subject, string body, MessageAnswers answers, DateTime utcNow)
    {
        var missing = MessageText.Missing(subject, body, to.Values).ToList();
        if (isEmail && to.Account.PostalAddress is null)
        {
            missing.Add(MessagePiece.PostalAddress);
        }

        if (missing.Count > 0)
        {
            return MessageErrors.Incomplete(missing);
        }

        var unfilled = new[] { ("subject", subject), ("body", body) }
            .Select(f => (Field: f.Item1, Text: EmailRules.UnfilledPlaceholder(f.Item2)))
            .Where(f => f.Text is not null)
            .ToDictionary(f => f.Field, f => new[] { $"Replace {f.Text} with what it stands for." });
        if (unfilled.Count > 0)
        {
            return Error.Validation(unfilled);
        }

        if (answers.AskedBefore)
        {
            return null;
        }

        var zone = to.Account.TimeZoneId;
        if (to.Observed is { ObservationWrittenUtc: { } written } about && ObservationRules.IsIn(about.Observation, subject, body))
        {
            if (ObservationRules.IsOld(written, utcNow, zone))
            {
                return MessageErrors.ObservationOld(ObservationRules.OldNote(written, utcNow, zone));
            }

            if (about.ObservationUsedUtc is { } used && !answers.ObservationAgain)
            {
                return MessageErrors.ObservationUsed(ObservationRules.UsedNote(used, about.ObservationUsedWith, utcNow, zone));
            }
        }

        var words = WordsToAvoid.In(subject, body, to.Account.NeverUseWords, to.Company?.Name, to.Observed.Observation);
        return words.Count > 0 && !answers.WordsAnyway ? MessageErrors.Words(words) : null;
    }
}

/// <summary>Why a message does not go out yet. Codes are stable.</summary>
public static class MessageErrors
{
    public const string IncompleteCode = "message_incomplete";
    public const string ObservationOldCode = "observation_old";
    public const string ObservationUsedCode = "observation_used";
    public const string WordsCode = "words_to_avoid";
    public const string FooterChangedCode = "footer_changed";
    public const string ObservationFromCompanyCode = "observation_from_company";

    public static Error FooterChanged { get; } = Error.Conflict(
        FooterChangedCode, "What the app adds under the message changed since you opened this. Nothing was sent. Look at it and try again.");

    public static Error ObservationFromCompany { get; } = Error.Rule(
        ObservationFromCompanyCode, "This person has a company, so what you noticed is written there.");

    /// <summary>409 with <c>missing</c>: every <see cref="MessagePiece"/> to fill in.</summary>
    public static Error Incomplete(IReadOnlyList<MessagePiece> missing)
    {
        var names = missing.Select(NameOf).ToList();
        var list = names.Count == 1 ? names[0] : $"{string.Join(", ", names.SkipLast(1))} and {names[^1]}";
        return Error.Conflict(IncompleteCode, $"This message still needs {list}.", new Dictionary<string, object?> { ["missing"] = missing });
    }

    public static Error ObservationOld(string note) => Error.Conflict(ObservationOldCode, $"{note} Is what you noticed still true?");

    public static Error ObservationUsed(string note) => Error.Conflict(ObservationUsedCode, note);

    public static Error Words(IReadOnlyList<string> words) =>
        Error.Conflict(WordsCode, WordsToAvoid.Sentence(words), new Dictionary<string, object?> { ["words"] = words });

    private static string NameOf(MessagePiece piece) => piece switch
    {
        MessagePiece.Observation => "what you noticed about them",
        MessagePiece.WhatWeDo => "what you do",
        MessagePiece.MyName => "your name",
        MessagePiece.MyBusiness => "your business name",
        MessagePiece.Company => "a company",
        MessagePiece.FirstName => "a first name",
        _ => "your postal address",
    };
}

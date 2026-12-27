using System.Globalization;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Email;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Today;

namespace BragaDesk.Domain.Contacts;

/// <summary>A teammate reached them.</summary>
/// <param name="Id">The same for an email while it is on its way and once it is on the timeline.</param>
/// <param name="With">First name of the person it was with; null when it was the company itself.</param>
public sealed record TeamContact(Guid Id, Guid UserId, string UserName, ActivityType Type, DateTime OccurredUtc, string? With);

/// <summary>The user in charge.</summary>
public sealed record InCharge(Guid UserId, string UserName);

/// <summary>What is known before someone is contacted.</summary>
/// <param name="Name">Who the message or call is for: "Odette", or the company.</param>
/// <param name="Account">Whom a teammate can be in charge of: the company, or a person without one.</param>
/// <param name="InCharge">Only when it is a teammate.</param>
/// <param name="Contacts">Of teammates only.</param>
/// <param name="LastEmailedUtc">When the user last emailed them.</param>
public sealed record ContactFacts(string Name, string Account, InCharge? InCharge, IReadOnlyList<TeamContact> Contacts, DateTime? LastEmailedUtc);

/// <param name="Text">"Ana called Odette yesterday." Without the "Contact them anyway?".</param>
/// <param name="Seen">Handed back with the answer, so the same thing is not asked again, and something new is.</param>
/// <param name="When">When the user last emailed them, when that is part of it: "yesterday".</param>
public sealed record AskedContact(string Text, string Seen, string? When, bool IsAboutTeam);

/// <summary>
/// The one question before contacting someone: a teammate is in charge of them or reached them lately, or the user emailed them
/// in the last days. Pure: time and facts are passed in.
/// </summary>
public static class ContactQuestion
{
    /// <summary>A teammate's contact is asked about for this many days of the account's calendar.</summary>
    public const int TeamDays = 14;

    /// <summary>Longer than any <see cref="AskedContact.Seen"/> can be.</summary>
    public const int SeenMaxLength = 500;

    private const int MostTeammates = 3;

    /// <summary>Teammates' contacts from this instant on can matter.</summary>
    public static DateTime CountsFrom(DateTime utcNow, string timeZoneId) =>
        AccountCalendar.StartOfDay(AccountCalendar.Today(utcNow, timeZoneId).AddDays(-TeamDays), timeZoneId);

    /// <summary>Null: nothing to ask, or all of it was answered already.</summary>
    /// <param name="seen">What the user said yes to.</param>
    /// <param name="ownIsFine">The user's own email of the last days is no question (any more).</param>
    /// <param name="settledUntilUtc">
    /// Answering their message, or sending the same one again: only what a teammate did after this instant is new.
    /// </param>
    public static AskedContact? Ask(ContactFacts facts, DateTime utcNow, string timeZoneId, string? seen, bool ownIsFine, DateTime? settledUntilUtc)
    {
        var today = AccountCalendar.Today(utcNow, timeZoneId);
        var from = CountsFrom(utcNow, timeZoneId);
        var answered = (seen ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);

        var contacts = facts.Contacts
            .Where(c => c.OccurredUtc >= from && !(c.OccurredUtc <= settledUntilUtc))
            .GroupBy(c => c.UserId)
            .Select(g => g.OrderByDescending(c => c.OccurredUtc).ThenBy(c => c.Id).First())
            .OrderByDescending(c => c.OccurredUtc).ThenBy(c => c.Id)
            .Take(MostTeammates)
            .ToList();
        var inCharge = settledUntilUtc is null ? facts.InCharge : null;
        var when = EmailRules.RecentlyEmailed(facts.LastEmailedUtc, utcNow, timeZoneId);

        var own = when is null ? null : $"o:{facts.LastEmailedUtc!.Value.Ticks}";
        var ownIsNew = own is not null && !ownIsFine && !answered.Contains(own);
        var contactIsNew = contacts.Any(c => !answered.Contains(Part(c)));
        var chargeIsNew = inCharge is not null && !answered.Any(p => p.Contains(inCharge.UserId.ToString("N"), StringComparison.Ordinal));
        if (!ownIsNew && !contactIsNew && !chargeIsNew)
        {
            return null;
        }

        var sentences = new List<string>();
        if (when is not null && !ownIsFine)
        {
            sentences.Add($"You emailed {facts.Name} {when}.");
        }

        if (inCharge is not null)
        {
            var theirs = contacts.Find(c => c.UserId == inCharge.UserId);
            sentences.Add($"{inCharge.UserName} is in charge of {facts.Account}{(theirs is null ? string.Empty : $", and {Did(theirs, today, timeZoneId)}")}.");
        }

        sentences.AddRange(contacts.Where(c => c.UserId != inCharge?.UserId).Select(c => $"{c.UserName} {Did(c, today, timeZoneId)}."));

        var parts = contacts.Select(Part).ToList();
        if (inCharge is not null)
        {
            parts.Insert(0, $"i:{inCharge.UserId:N}");
        }

        if (own is not null && !ownIsFine)
        {
            parts.Insert(0, own);
        }

        return new AskedContact(string.Join(' ', sentences), string.Join(',', parts), ownIsFine ? null : when, inCharge is not null || contacts.Count > 0);
    }


    private static string Part(TeamContact c) => $"c:{c.UserId:N}:{c.Id:N}";

    private static string Did(TeamContact c, DateOnly today, string timeZoneId)
    {
        var who = c.With ?? "them";
        var on = AccountCalendar.Today(c.OccurredUtc, timeZoneId);
        var days = today.DayNumber - on.DayNumber;
        var when = days < 0 ? $"on {on.ToString("MMMM d", CultureInfo.InvariantCulture)}" : TodayText.Ago(days);
        return c.Type switch
        {
            ActivityType.Call => $"called {who} {when}",
            ActivityType.Email => $"emailed {who} {when}",
            ActivityType.LinkedInMessage => $"wrote to {who} on LinkedIn {when}",
            _ => days < 0 ? $"has a meeting with {who} {when}" : $"met {who} {when}",
        };
    }
}

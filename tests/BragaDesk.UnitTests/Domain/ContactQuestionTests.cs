using BragaDesk.Domain.Contacts;
using BragaDesk.Domain.Enums;

namespace BragaDesk.UnitTests.Domain;

/// <summary>"Ana called them yesterday." Now is Wednesday, December 16, 2026, noon in New York.</summary>
public sealed class ContactQuestionTests
{
    private const string Zone = "America/New_York";
    private static readonly DateTime Now = new(2026, 12, 16, 17, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Ana = Guid.NewGuid();
    private static readonly Guid Pat = Guid.NewGuid();

    private static TeamContact By(Guid user, int days, ActivityType type = ActivityType.Call, string? with = null, double hours = 0) =>
        new(Guid.NewGuid(), user, user == Ana ? "Ana" : "Pat", type, Now.AddDays(-days).AddHours(-hours), with);

    private static ContactFacts Facts(TeamContact[]? contacts = null, bool anaInCharge = false, int? ownEmail = null) =>
        new("Odette", "Cobblewick", anaInCharge ? new InCharge(Ana, "Ana") : null, contacts ?? [], ownEmail is { } days ? Now.AddDays(-days) : null);

    private static AskedContact? Ask(ContactFacts facts, string? seen = null, bool ownIsFine = false, DateTime? settled = null) =>
        ContactQuestion.Ask(facts, Now, Zone, seen, ownIsFine, settled);

    [Fact]
    public void Nothing_happened_nothing_is_asked() => Assert.Null(Ask(Facts()));

    [Theory]
    [InlineData(ActivityType.Call, 1, null, "Ana called them yesterday.")]
    [InlineData(ActivityType.Email, 0, "Odette", "Ana emailed Odette today.")]
    [InlineData(ActivityType.LinkedInMessage, 3, "Odette", "Ana wrote to Odette on LinkedIn 3 days ago.")]
    [InlineData(ActivityType.Meeting, 14, null, "Ana met them 14 days ago.")]
    [InlineData(ActivityType.Meeting, -5, "Odette", "Ana has a meeting with Odette on December 21.")]
    public void Says_who_how_and_when(ActivityType type, int days, string? with, string text)
    {
        var asked = Ask(Facts([By(Ana, days, type, with)]))!;
        Assert.Equal((text, true, null), (asked.Text, asked.IsAboutTeam, asked.When));
    }

    [Fact]
    public void Fourteen_days_of_the_calendar_and_not_one_more()
    {
        Assert.NotNull(Ask(Facts([By(Ana, 14, hours: 11.5)]))); // just after midnight in New York
        Assert.Null(Ask(Facts([By(Ana, 14, hours: 12.5)])));
    }

    [Fact]
    public void The_one_in_charge_is_named_once_with_what_they_did()
    {
        Assert.Equal("Ana is in charge of Cobblewick.", Ask(Facts(anaInCharge: true))!.Text);
        Assert.Equal("Ana is in charge of Cobblewick, and called them yesterday.", Ask(Facts([By(Ana, 1)], anaInCharge: true))!.Text);
        Assert.Equal(
            "Ana is in charge of Cobblewick. Pat emailed them 2 days ago.",
            Ask(Facts([By(Pat, 2, ActivityType.Email)], anaInCharge: true))!.Text);
    }

    [Fact]
    public void One_question_for_my_own_email_and_for_the_team()
    {
        var asked = Ask(Facts([By(Ana, 2)], ownEmail: 1))!;
        Assert.Equal(("You emailed Odette yesterday. Ana called them 2 days ago.", "yesterday", true), (asked.Text, asked.When, asked.IsAboutTeam));
        Assert.False(Ask(Facts(ownEmail: 1))!.IsAboutTeam);
        Assert.Null(Ask(Facts(ownEmail: 4)));
        Assert.Equal("Ana called them 2 days ago.", Ask(Facts([By(Ana, 2)], ownEmail: 1), ownIsFine: true)!.Text);
    }

    [Fact]
    public void Only_the_latest_of_each_teammate()
    {
        var asked = Ask(Facts([By(Ana, 5, ActivityType.Email), By(Pat, 3), By(Ana, 1)]))!;
        Assert.Equal("Ana called them yesterday. Pat called them 3 days ago.", asked.Text);
    }

    [Fact]
    public void What_was_answered_is_not_asked_again_but_something_new_is()
    {
        var call = By(Ana, 2);
        var facts = Facts([call], anaInCharge: true, ownEmail: 1);
        var seen = Ask(facts)!.Seen;
        Assert.InRange(seen.Length, 1, ContactQuestion.SeenMaxLength);
        Assert.Null(Ask(facts, seen));

        Assert.NotNull(Ask(facts with { Contacts = [call, By(Ana, 0)] }, seen)); // Ana again
        Assert.NotNull(Ask(facts with { Contacts = [call, By(Pat, 0)] }, seen)); // somebody else
        Assert.NotNull(Ask(facts with { LastEmailedUtc = Now }, seen));          // and I again
        Assert.NotNull(Ask(facts with { InCharge = new InCharge(Pat, "Pat") }, seen));
    }

    [Fact]
    public void Being_put_in_charge_by_the_very_contact_that_was_answered_is_nothing_new()
    {
        var call = By(Ana, 0);
        var seen = Ask(Facts([call]))!.Seen;
        Assert.Null(Ask(Facts([call], anaInCharge: true), seen));
    }

    [Fact]
    public void A_made_up_answer_answers_nothing()
    {
        foreach (var seen in new[] { "", ",", "yes", "c:", $"i:{Pat:N}" })
        {
            Assert.NotNull(Ask(Facts([By(Ana, 1)], anaInCharge: true), seen));
        }
    }

    [Fact]
    public void Answering_a_message_asks_only_about_what_came_after_it()
    {
        var reply = Now.AddDays(-2);
        Assert.Null(Ask(Facts([By(Ana, 3)], anaInCharge: true), ownIsFine: true, settled: reply));
        Assert.Equal("Ana called them yesterday.", Ask(Facts([By(Ana, 1)], anaInCharge: true), ownIsFine: true, settled: reply)!.Text);
    }

    [Fact]
    public void The_longest_answer_fits()
    {
        var many = Enumerable.Range(0, 10).Select(i => new TeamContact(Guid.NewGuid(), Guid.NewGuid(), $"U{i}", ActivityType.Call, Now.AddHours(-i), null)).ToArray();
        Assert.InRange(Ask(Facts(many, anaInCharge: true, ownEmail: 0))!.Seen.Length, 1, ContactQuestion.SeenMaxLength);
    }
}

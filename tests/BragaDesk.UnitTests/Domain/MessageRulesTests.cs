using BragaDesk.Application.Features.Messages;
using BragaDesk.Application.Features.Templates;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Messages;

namespace BragaDesk.UnitTests.Domain;

/// <summary>The footer, greetings, the observation, missing pieces and words to avoid. No database, fixed times.</summary>
public sealed class MessageRulesTests
{
    private const string Zone = "America/New_York";
    private static readonly MessageValues Nobody = new(null, "Acme", "Sam", "Rivera Co", "We fix roofs.", "rivera.example");
    private static readonly MessageValues Odette = Nobody with { PersonName = "Odette Smith" };

    // ---- Footer ------------------------------------------------------------------------------------------------------

    [Fact]
    public void The_footer_is_the_address_then_the_opt_out_sentence()
    {
        Assert.Equal("1 Main St\nMapleton, NC 28000\n\nNo? Say so.", EmailFooter.Build(" 1 Main St\r\nMapleton, NC 28000 ", " No? Say so. "));
        Assert.Null(EmailFooter.Build(null, "No? Say so."));
        Assert.Null(EmailFooter.Build("  ", "No? Say so."));
        Assert.Equal("Hi\n\nF", EmailFooter.Append("Hi", "F"));
        Assert.Equal("Hi", EmailFooter.Append("Hi", null));
    }

    [Fact]
    public void The_standard_opt_out_sentence_is_there_from_the_start_and_comes_back_when_emptied()
    {
        const string standard = "Not interested? Reply \"no thanks\" and I won't write again.";
        var account = Account.Create("Rivera Co");
        Assert.Equal(standard, account.OptOutSentence);
        account.SetOptOutSentence("Just say\n stop.");
        Assert.Equal("Just say stop.", account.OptOutSentence);
        account.SetOptOutSentence(" ");
        Assert.Equal(standard, account.OptOutSentence);
    }

    [Theory]
    [InlineData("Thanks\n\n1 Main St\nMapleton", true)] // the account's own address
    [InlineData("Thanks\n\n99 Oak Ave, Cedar Point, NC 28001", true)]
    [InlineData("Thanks\nP.O. Box 12", true)]
    [InlineData("If you'd rather not hear from me, just reply and I won't write again.", true)]
    [InlineData("If you’d rather not hear from me, just reply.", true)]
    [InlineData("Reply \"no thanks\" to stop.", true)]
    [InlineData("I haven't heard back, so I'll leave it here and won't keep writing.", false)]
    [InlineData("Hi, how is the roof?", false)]
    public void An_older_template_with_its_own_footer_is_noticed(string body, bool expected) =>
        Assert.Equal(expected, EmailFooter.IsAlreadyIn(body, "1 Main St\nMapleton, NC 28000", AccountDefaults.OptOutSentence));

    [Theory]
    [InlineData("{PostalAddress}")]
    [InlineData("{postaladdress}")]
    [InlineData("{ PostalAddress }")]
    public void The_postal_address_is_not_a_placeholder(string token)
    {
        Assert.Equal("The app adds your address by itself.", MessageText.Problem($"Thanks\n{token}"));
        var refused = new CreateTemplateCommandValidator().Validate(new CreateTemplateCommand("T", MessageChannel.Email, "Hi", token));
        Assert.Equal("The app adds your address by itself.", Assert.Single(refused.Errors).ErrorMessage);
    }

    // ---- Greetings ---------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("Hi {FirstName},\n\nText", "Hi Odette,\n\nText", "Hello,\n\nText")]
    [InlineData("Hi {FirstName},\r\n\r\nText", "Hi Odette,\r\n\r\nText", "Hello,\r\n\r\nText")]
    [InlineData("Hello {FirstName},", "Hello Odette,", "Hello,")]
    [InlineData("Hey {FirstName},", "Hey Odette,", "Hello,")]
    [InlineData("Dear {FirstName},", "Dear Odette,", "Hello,")]
    [InlineData("dear {FirstName}:", "dear Odette:", "Hello:")]
    [InlineData("Good morning {FirstName},", "Good morning Odette,", "Hello,")]
    [InlineData("Good afternoon, {FirstName}.", "Good afternoon, Odette.", "Hello.")]
    [InlineData("Hi {FirstName}!", "Hi Odette!", "Hello!")]
    [InlineData("Hi {FirstName}", "Hi Odette", "Hello")]
    [InlineData("Hi {FirstName} - a question", "Hi Odette - a question", "Hello - a question")]
    [InlineData("Hi {FirstName}, I'm {MyName}.", "Hi Odette, I'm Sam.", "Hello, I'm Sam.")] // LinkedIn
    [InlineData("Thanks, {FirstName}!", "Thanks, Odette!", "Thanks, {FirstName}!")] // not a greeting: it is missing
    [InlineData("Hi {FirstName} and team,", "Hi Odette and team,", "Hi {FirstName} and team,")]
    [InlineData("I said hi {FirstName},", "I said hi Odette,", "I said hi {FirstName},")]
    public void A_greeting_without_a_name_is_hello(string template, string named, string nameless)
    {
        Assert.Equal(named, MessageText.Fill(template, Odette));
        Assert.Equal(nameless, MessageText.Fill(template, Nobody));
        Assert.Equal(nameless.Contains('{'), MessageText.Missing(null, MessageText.Fill(template, Nobody), Nobody).Contains(MessagePiece.FirstName));
    }

    [Theory]
    [InlineData("Rivera Co · {Website}", "Rivera Co · rivera.example", "Rivera Co")]
    [InlineData("Rivera Co · {Website}\nBye", "Rivera Co · rivera.example\nBye", "Rivera Co\nBye")]
    [InlineData("See {Website}", "See rivera.example", "See ")]
    public void An_empty_website_takes_its_dot_with_it(string template, string with, string without)
    {
        Assert.Equal(with, MessageText.Fill(template, Odette));
        Assert.Equal(without, MessageText.Fill(template, Odette with { Website = " " }));
        Assert.Empty(MessageText.Missing(null, MessageText.Fill(template, Odette with { Website = null }), Odette with { Website = null }));
    }

    // ---- Missing pieces ----------------------------------------------------------------------------------------------

    private static MessageContact Contact(Action<Account>? change = null, Company? company = null, Person? person = null)
    {
        var account = Account.Create("Rivera Co");
        account.SetPostalAddress("1 Main St");
        change?.Invoke(account);
        company ??= person is null ? Company.Create(account.Id, "Acme", source: Source.Other) : null;
        return new MessageContact(person, company, account, "Sam");
    }

    private static readonly DateTime Now = new(2026, 12, 24, 17, 0, 0, DateTimeKind.Utc);

    private static string? Code(MessageContact to, string body, MessageAnswers? answers = null, bool isEmail = true, string subject = "Hello") =>
        MessageCheck.Refuse(to, isEmail, subject, body, answers ?? new(), Now)?.Code;

    [Fact]
    public void Everything_that_is_missing_is_named_together()
    {
        var alone = Person.Create(Guid.NewGuid(), "Pat Lee", source: Source.Other);
        var to = Contact(a => a.SetPostalAddress(null), person: alone);

        var refusal = MessageCheck.Refuse(to, true, "About {Company}", "Hi! {Observation} {WhatWeDo}", new(), Now)!;

        Assert.Equal("message_incomplete", refusal.Code);
        Assert.Equal(
            [MessagePiece.Observation, MessagePiece.WhatWeDo, MessagePiece.Company, MessagePiece.PostalAddress],
            Assert.IsAssignableFrom<IReadOnlyList<MessagePiece>>(refusal.Details!["missing"]));
        Assert.Equal("This message still needs what you noticed about them, what you do, a company and your postal address.", refusal.Message);
    }

    [Fact]
    public void Only_what_the_message_asks_for_is_missing_and_LinkedIn_needs_no_address()
    {
        Assert.Null(Code(Contact(), "Following up."));
        Assert.Equal("message_incomplete", Code(Contact(a => a.SetPostalAddress(null)), "Following up."));
        Assert.Null(Code(Contact(a => a.SetPostalAddress(null)), "Following up.", isEmail: false));
        Assert.Equal("message_incomplete", Code(Contact(), "Thanks, {FirstName}"));
        var nameless = new MessageValues(null, null, " ", null, null, null);
        Assert.Equal(
            [MessagePiece.WhatWeDo, MessagePiece.MyName, MessagePiece.MyBusiness, MessagePiece.Company, MessagePiece.FirstName], MessageText.Empty(nameless));
        Assert.Equal([MessagePiece.MyName, MessagePiece.MyBusiness], MessageText.Missing("{MyName}", "{MyBusiness}", nameless));
    }

    // ---- The observation ---------------------------------------------------------------------------------------------

    private static Company Observed(string text, DateTime written)
    {
        var company = Company.Create(Guid.NewGuid(), "Acme", source: Source.Other);
        company.WriteObservation(text, written);
        return company;
    }

    [Fact]
    public void Another_text_is_new_and_unused_and_the_same_text_changes_nothing()
    {
        var company = Observed("  Your new\n sign is great. ", Now.AddDays(-9));
        Assert.Equal(("Your new sign is great.", Now.AddDays(-9), null), (company.Observation, company.ObservationWrittenUtc!.Value, company.ObservationUsedUtc));

        company.UseObservation(Now.AddDays(-1), "Odette");
        company.WriteObservation("Your new sign is great.", Now);
        Assert.Equal((Now.AddDays(-9), Now.AddDays(-1), "Odette"), (company.ObservationWrittenUtc!.Value, company.ObservationUsedUtc!.Value, company.ObservationUsedWith));

        company.WriteObservation("Your new sign is very good.", Now);
        Assert.Equal((Now, null, null), (company.ObservationWrittenUtc!.Value, company.ObservationUsedUtc, company.ObservationUsedWith));

        company.WriteObservation(" ", Now);
        Assert.Equal((null, null), (company.Observation, company.ObservationWrittenUtc));
        company.UseObservation(Now, "Odette"); // nothing to use
        Assert.Null(company.ObservationUsedUtc);
        Assert.Throws<DomainException>(() => company.WriteObservation("{Company}", Now));
        Assert.Throws<DomainException>(() => company.WriteObservation(new string('x', ObservationRules.MaxLength + 1), Now));
    }

    [Fact]
    public void Used_before_asks_first_and_only_when_the_message_says_it()
    {
        var company = Observed("Your sign is great.", Now.AddDays(-9));
        var to = Contact(company: company);
        Assert.Null(Code(to, "Hi. Your sign is great. Bye"));

        company.UseObservation(new DateTime(2026, 12, 20, 3, 0, 0, DateTimeKind.Utc), "Odette"); // the evening of the 19th in New York
        var asked = MessageCheck.Refuse(to, true, "Hi", "Your sign is great.", new(), Now)!;
        Assert.Equal(("observation_used", "You used this on Dec 19 with Odette."), (asked.Code, asked.Message));
        Assert.Null(Code(to, "Your sign is great.", new(ObservationAgain: true)));
        Assert.Null(Code(to, "Following up."));
        Assert.Equal("You used this on Dec 19, 2025.", ObservationRules.UsedNote(new DateTime(2025, 12, 19, 17, 0, 0, DateTimeKind.Utc), null, Now, Zone));
    }

    // Midnight in New York is 05:00 UTC in winter and 04:00 in summer: Now is Dec 24, and 60 days before it is Oct 25.
    [Theory]
    [InlineData("2026-10-25T04:00:00Z", Zone, false)] // the first instant of day 60
    [InlineData("2026-10-25T03:59:59Z", Zone, true)] // still Oct 24 there: day 61
    [InlineData("2026-10-25T03:59:59Z", "UTC", false)] // already Oct 25
    [InlineData("2026-12-24T16:00:00Z", Zone, false)]
    public void More_than_60_days_are_counted_in_the_accounts_calendar(string written, string zone, bool old) =>
        Assert.Equal(old, ObservationRules.IsOld(DateTime.Parse(written, null, System.Globalization.DateTimeStyles.AdjustToUniversal), Now, zone));

    [Fact]
    public void An_old_one_has_to_be_confirmed_which_renews_its_date()
    {
        var company = Observed("Your sign is great.", Now.AddDays(-61));
        company.UseObservation(Now.AddDays(-30), null);
        var to = Contact(company: company);

        var refusal = MessageCheck.Refuse(to, true, "Hi", "Your sign is great.", new(ObservationAgain: true), Now)!;
        Assert.Equal(("observation_old", "You wrote this on Oct 24. Is what you noticed still true?"), (refusal.Code, refusal.Message));

        company.RenewObservation(Now);
        Assert.Equal((Now, Now.AddDays(-30)), (company.ObservationWrittenUtc!.Value, company.ObservationUsedUtc!.Value));
        Assert.Null(Code(to, "Your sign is great.", new(ObservationAgain: true)));
    }

    // ---- Words to never use ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("I'm a developer.", true)]
    [InlineData("A DEVELOPER wrote this", true)]
    [InlineData("web-developer", true)]
    [InlineData("They redeveloper it", false)]
    [InlineData("Two developers", false)]
    [InlineData("How is Dev Developer Homes?", false)] // the company's name
    [InlineData("I saw your developer sign.", false)] // the observation
    [InlineData("I saw your developer sign. I'm a developer.", true)]
    public void Words_are_matched_whole_in_any_case_and_not_in_their_name_or_the_observation(string body, bool found)
    {
        var company = Company.Create(Guid.NewGuid(), "Dev Developer Homes", source: Source.Other);
        company.WriteObservation("I saw your developer sign.", Now);
        var to = Contact(a => a.SetNeverUseWords(["developer", "synergy"]), company);

        Assert.Equal(found ? "words_to_avoid" : null, Code(to, body));
        Assert.Null(Code(to, body, new(WordsAnyway: true)));
    }

    [Fact]
    public void The_subject_counts_the_footer_does_not_and_all_words_are_named()
    {
        var to = Contact(a =>
        {
            a.SetNeverUseWords(["developer", "synergy", "thanks"]); // "no thanks" is in the opt-out sentence
            a.SetPostalAddress("1 Developer Way");
        });
        Assert.Null(Code(to, "Hi."));
        Assert.Equal("This message says \"developer\" and \"synergy\".", MessageCheck.Refuse(to, true, "Synergy", "I'm a developer", new(), Now)!.Message);
        Assert.Equal("This message says \"synergy\".", MessageCheck.Refuse(to, true, "Synergy", "Hi", new(), Now)!.Message);
    }

    [Fact]
    public void A_short_company_name_does_not_hide_part_of_a_word() =>
        Assert.Equal(["developer"], WordsToAvoid.In(null, "I'm a developer", ["developer"], "Dev", null));
}

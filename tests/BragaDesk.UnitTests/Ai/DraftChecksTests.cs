using BragaDesk.Domain.Messages;

namespace BragaDesk.UnitTests.Ai;

public sealed class DraftChecksTests
{
    private static IReadOnlyList<string> Check(string draft, string[]? given = null, string[]? own = null, string[]? never = null) =>
        DraftChecks.Problems(draft, given ?? [], own ?? [], never ?? []);

    [Theory]
    [InlineData("I can offer synergy.", "synergy")]
    [InlineData("A Game-Changer for you.", "game-changer")]
    [InlineData("Let me circle back on this.", "circle back")]
    public void A_word_never_to_use_is_found_in_any_case(string draft, string word) => Assert.Contains(word, Assert.Single(Check(draft, never: [word])));

    [Fact]
    public void Only_whole_words_count() => Assert.Empty(Check("We discussed the leverages.", never: ["leverage", "disc"]));

    [Theory]
    [InlineData("It costs $4,800.")]
    [InlineData("It costs 4.8k.")]
    [InlineData("We have 20 customers.")]
    [InlineData("We have twenty customers.")]
    [InlineData("It saves half the time.")]
    [InlineData("I can come on Tuesday.")]
    [InlineData("I can come tomorrow.")]
    [InlineData("I can come on January 5.")]
    [InlineData("I can come on 1/5.")]
    [InlineData("Call me at 704-555-0142.")]
    [InlineData("See www.acme.example.")]
    [InlineData("See acme.com/roofs.")]
    [InlineData("Write to me@acme.example.")]
    [InlineData("It takes 30% less.")]
    public void A_fact_the_AI_was_not_given_is_refused(string draft) => Assert.Single(Check(draft, ["Talked about the roof."]));

    [Theory]
    [InlineData("It costs $4,800.", "budget is 4.8k")]
    [InlineData("It costs $4,800.00.", "budget is 4,800 dollars")]
    [InlineData("I can come on Tuesday.", "Prefers TUESDAY")]
    [InlineData("I can come on January 5.", "free on 1/5")]
    [InlineData("I can come on the 5th of January.", "free on 2027-01-05")]
    [InlineData("Call me at (704) 555-0142.", "704-555-0142")]
    [InlineData("See https://www.acme.example/roofs/.", "acme.example/roofs")]
    [InlineData("Write to me@acme.example.", "ME@acme.example")]
    [InlineData("I sent three options.", "sent 3 options")]
    public void The_same_fact_written_another_way_passes(string draft, string given) => Assert.Empty(Check(draft, [given]));

    [Fact]
    public void A_day_of_the_month_does_not_allow_that_number_of_something_else()
    {
        Assert.Single(Check("We have 20 customers.", ["Thursday, December 20, 2026: call."]));
        Assert.Single(Check("It costs 704 dollars.", ["Call 704-555-0142."]));
    }

    [Theory]
    [InlineData("I work with small businesses.")]
    [InlineData("I help local companies.")]
    [InlineData("I work with family-owned businesses.")]
    [InlineData("I work with companies in the area.")]
    [InlineData("I work around your area.")]
    [InlineData("I help shops in Juniper County.")]
    [InlineData("A business of your size needs this.")]
    [InlineData("I came across your website.")]
    [InlineData("I chose you because of that.")]
    [InlineData("Your business stood out.")]
    public void The_reader_is_never_described_by_size_area_or_why_we_chose_them(string draft) => Assert.NotEmpty(Check(draft, [draft]));

    [Fact]
    public void What_the_user_wrote_in_the_template_stays_their_choice() =>
        Assert.Empty(Check("I work with small businesses.", own: ["Hi, I work with small businesses."]));

    [Fact]
    public void A_plain_message_passes() => Assert.Empty(Check(
        "Hi {FirstName},\n\nThank you for the call about the roof. One question: may I send the quote by email?\n\nThank you,\n{MyName}"));
}

using BragaDesk.Domain.Capture;

namespace BragaDesk.UnitTests.Capture;

public sealed class TeammateNamesTests
{
    private static readonly Teammate Ana = new(Guid.NewGuid(), "Ana Límason");
    private static readonly Teammate Will = new(Guid.NewGuid(), "Will Tarn");
    private static readonly Teammate[] Team = [Ana, Will];

    [Theory]
    [InlineData("Ana will send the quote", true)]
    [InlineData("tell ana to call", true)]
    [InlineData("Ana's going there", true)]
    [InlineData("ask Ana Limason, please", true)]
    [InlineData("called Anabel", false)]
    [InlineData("write to ana@x.example", false)]
    [InlineData("see x.example/ana-page", false)]
    [InlineData("banana", false)]
    public void Finds_whole_names_only(string text, bool found) =>
        Assert.Equal(found, TeammateNames.In(text, Team).Contains(Ana.Id));

    [Theory]
    [InlineData("they will call back", false)]
    [InlineData("Will goes there on Friday", true)]
    public void A_name_that_is_a_word_needs_its_capital_letter(string text, bool found) =>
        Assert.Equal(found, TeammateNames.In(text, Team).Contains(Will.Id));

    [Fact]
    public void Hides_the_whole_name_and_leaves_the_rest_as_it_was()
    {
        string Hide(string text) => TeammateNames.Hide(text, Team, _ => false);
        Assert.Equal("Talked to Odette. a colleague sends the quote, a colleague's idea.", Hide("Talked to Odette. Ana Límason sends the quote, Ana's idea."));
        Assert.Equal("write to ana@x.example", Hide("write to ana@x.example"));
        Assert.Equal("Nothing here", Hide("Nothing here"));
    }

    [Fact]
    public void A_customer_with_the_same_name_stays() =>
        Assert.Equal("Talked to Ana", TeammateNames.Hide("Talked to Ana", Team, name => name == "Ana"));

    [Fact]
    public void The_title_gets_the_name_back() => Assert.Equal("Ask Ana $1 for the quote", TeammateNames.Show("Ask a colleague for the quote", "Ana $1"));
}

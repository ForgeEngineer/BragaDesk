using BragaDesk.Domain.Capture;

namespace BragaDesk.UnitTests.Capture;

public sealed class ContactMatcherTests
{
    private static readonly ContactOption Acme = Company("Acme Roofing, LLC");
    private static readonly ContactOption Beta = Company("Beta Dental");
    private static readonly ContactOption BetaAuto = Company("Beta Auto");
    private static readonly ContactOption Mike = Person("Mike Johnson", Acme);
    private static readonly ContactOption OtherMike = Person("Mike Stone", Beta);
    private static readonly ContactOption Rod = Person("Rod (Rodrick) Pennywhistle", Beta);
    private static readonly ContactOption Rene = Person("René O'Brien", null);
    private static readonly ContactOption[] Companies = [Acme, Beta, BetaAuto];
    private static readonly ContactOption[] People = [Mike, OtherMike, Rod, Rene];

    private static ContactMatch Find(string? person, string? company = null, ContactOption[]? people = null) =>
        ContactMatcher.Find(person, company, people ?? People, Companies);

    [Theory]
    [InlineData("Rod")]
    [InlineData("rodrick")]
    [InlineData("Rod Pennywhistle")]
    [InlineData("Mr. Pennywhistle")]
    public void One_clear_match_is_used(string name)
    {
        var match = Find(name);
        Assert.Equal((ContactState.Found, Rod), (match.State, Assert.Single(match.Options)));
    }

    [Theory]
    [InlineData("Rene OBrien")]
    [InlineData("O’Brien's")]
    public void Accents_and_apostrophes_do_not_matter(string name) => Assert.Equal(Rene, Assert.Single(Find(name).Options));

    [Fact]
    public void Two_Mikes_are_asked_about_and_a_company_settles_it()
    {
        var match = Find("Mike");
        Assert.Equal(ContactState.Choose, match.State);
        Assert.Equal([Mike, OtherMike], match.Options);
        Assert.Equal("Mike", match.NewPersonName);

        Assert.Equal((ContactState.Found, Mike), (Find("Mike", "Acme").State, Find("Mike", "Acme").Options[0]));
        Assert.Equal(Mike, Assert.Single(Find("Mike Johnson").Options));
    }

    [Theory]
    [InlineData("Mik")]
    [InlineData("Mikey")]
    [InlineData("Michael")]  // a nickname is a guess
    [InlineData("Mike Jonson")]
    public void A_near_miss_is_never_taken(string name)
    {
        var match = Find(name);
        Assert.Equal(ContactState.New, match.State);
        Assert.Empty(match.Options);
        Assert.Equal(name, match.NewPersonName);
    }

    [Fact]
    public void A_full_name_wins_over_a_longer_one_that_holds_it()
    {
        var longer = Person("Mike Johnson Smith", null);
        Assert.Equal(Mike, Assert.Single(Find("Mike Johnson", people: [longer, Mike]).Options));
        Assert.Equal(ContactState.Choose, Find("Mike", people: [longer, Mike]).State);

        // Two people with exactly the same name are still two people.
        Assert.Equal(ContactState.Choose, Find("Mike Johnson", people: [Mike, Person("Mike Johnson", Beta)]).State);
    }

    [Fact]
    public void Companies_match_without_their_legal_ending()
    {
        Assert.Equal(Acme, Assert.Single(Find(null, "ACME Roofing Inc.").Options));
        Assert.Equal(Acme, Assert.Single(Find("Acme").Options)); // written where a person was expected
        Assert.Equal(ContactState.Choose, Find(null, "Beta").State);
        Assert.Equal((ContactState.New, "Gamma"), (Find(null, "Gamma").State, Find(null, "Gamma").NewCompanyName));
    }

    [Fact]
    public void A_new_person_at_a_known_company_joins_it()
    {
        var match = Find("Ana", "Acme");
        Assert.Equal((ContactState.New, "Ana", null, Acme), (match.State, match.NewPersonName, match.NewCompanyName, match.NewInCompany));
    }

    [Fact]
    public void The_same_name_at_another_company_is_offered_but_never_taken()
    {
        var match = Find("Rod", "Acme");
        Assert.Equal((ContactState.Choose, Acme), (match.State, match.NewInCompany));
        Assert.Equal([Rod], match.Options);

        var unknown = Find("Rod", "Gamma");
        Assert.Equal((ContactState.Choose, "Gamma"), (unknown.State, unknown.NewCompanyName));
    }

    [Fact]
    public void No_name_is_missing() => Assert.Equal(ContactState.Missing, Find(" ", null).State);

    private static ContactOption Company(string name) => new(null, Guid.CreateVersion7(), null, name, false);

    private static ContactOption Person(string name, ContactOption? company) => new(Guid.CreateVersion7(), company?.CompanyId, name, company?.CompanyName, false);
}

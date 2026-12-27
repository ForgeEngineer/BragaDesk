using BragaDesk.Domain.Email;

namespace BragaDesk.UnitTests.Replies;

public sealed class MailMatchTests
{
    private static readonly Guid Company = Guid.NewGuid();
    private static readonly MailContact Odette = new(Company, Guid.NewGuid());
    private static readonly MailContact Bob = new(Company, Guid.NewGuid());
    private static readonly MailContact Elsewhere = new(Guid.NewGuid(), Guid.NewGuid());

    [Fact]
    public void Nobody_we_know_and_no_answer_is_nobodys() => Assert.Null(MailMatch.Decide(null, false, [], []));

    [Fact]
    public void An_answer_from_the_address_we_wrote_to_is_theirs_even_when_it_is_shared() =>
        Assert.Equal(new MailOwner(Odette), MailMatch.Decide(Odette, true, [Odette, Bob], []));

    [Fact]
    public void An_answer_from_an_unknown_address_belongs_to_the_company_of_a_stranger() =>
        Assert.Equal(new MailOwner(new MailContact(Company, null), IsStranger: true), MailMatch.Decide(Odette, false, [], []));

    [Fact]
    public void An_answer_from_a_colleague_is_the_colleagues() => Assert.Equal(new MailOwner(Bob), MailMatch.Decide(Odette, false, [Bob], []));

    [Fact]
    public void A_shared_address_is_the_one_we_wrote_to_or_a_question()
    {
        Assert.Equal(new MailOwner(Elsewhere), MailMatch.Decide(null, false, [Odette, Elsewhere], [Elsewhere]));
        Assert.Equal(new MailOwner(null, IsUnclear: true), MailMatch.Decide(null, false, [Odette, Elsewhere], []));
        Assert.Equal(new MailOwner(null, IsUnclear: true), MailMatch.Decide(null, false, [Odette, Elsewhere], [Odette, Elsewhere]));
    }

    [Fact]
    public void A_person_and_their_own_company_with_one_address_are_one_contact() =>
        Assert.Equal(new MailOwner(Odette), MailMatch.Decide(null, false, [Odette, new MailContact(Company, null)], []));
}

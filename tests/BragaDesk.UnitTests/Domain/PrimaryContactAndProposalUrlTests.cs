using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;

namespace BragaDesk.UnitTests.Domain;

public sealed class PrimaryContactAndProposalUrlTests
{
    private static readonly Guid AccountId = Guid.CreateVersion7();
    private static readonly Guid CompanyId = Guid.CreateVersion7();

    [Fact]
    public void Only_a_live_person_with_a_company_can_be_primary()
    {
        Assert.Throws<DomainException>(() => Person.Create(AccountId, "Ana").MakePrimaryContact());

        var deleted = Person.Create(AccountId, "Ana", CompanyId);
        deleted.MarkDeleted(DateTime.UtcNow);
        Assert.Throws<DomainException>(deleted.MakePrimaryContact);
    }

    [Fact]
    public void Leaving_moving_or_deletion_clears_the_flag_but_staying_keeps_it()
    {
        var person = Primary();
        person.MoveToCompany(CompanyId);
        Assert.True(person.IsPrimaryContact);

        person.MoveToCompany(Guid.CreateVersion7());
        Assert.False(person.IsPrimaryContact);

        person = Primary();
        person.RemoveFromCompany();
        Assert.False(person.IsPrimaryContact);

        person = Primary();
        person.MarkDeleted(DateTime.UtcNow);
        Assert.False(person.IsPrimaryContact);
    }

    [Theory]
    [InlineData("https://docs.example/proposal?id=1#p2")]
    [InlineData("HTTP://docs.example")]
    public void Proposal_url_accepts_web_addresses(string url)
    {
        var deal = Deal.Create(AccountId, "Roof", CompanyId, null, proposalUrl: $" {url} ");
        Assert.Equal(url, deal.ProposalUrl);

        deal.SetProposalUrl(" ");
        Assert.Null(deal.ProposalUrl);
    }

    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("JavaScript://docs.example/%0aalert(1)")]
    [InlineData("java\nscript:alert(1)")]
    [InlineData("file:///C:/proposal.pdf")]
    [InlineData("C:\\proposal.pdf")]
    [InlineData("\\\\server\\proposal.pdf")]
    [InlineData("data:text/html,hi")]
    [InlineData("ftp://docs.example/p")]
    [InlineData("docs.example/proposal")]
    [InlineData("/proposal")]
    [InlineData("https://")]
    [InlineData("https://docs.example/my proposal")]
    public void Proposal_url_rejects_everything_else(string url)
    {
        Assert.False(WebLink.IsHttpUrl(url));
        Assert.Throws<DomainException>(() => Deal.Create(AccountId, "Roof", CompanyId, null, proposalUrl: url));
    }

    private static Person Primary()
    {
        var person = Person.Create(AccountId, "Ana", CompanyId);
        person.MakePrimaryContact();
        return person;
    }
}

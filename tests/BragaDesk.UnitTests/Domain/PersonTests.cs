using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;

namespace BragaDesk.UnitTests.Domain;

public sealed class PersonTests
{
    private static readonly Guid AccountId = Guid.CreateVersion7();

    [Fact]
    public void Create_keeps_an_imported_style_name_as_one_field()
    {
        var person = Person.Create(AccountId, "  Rod (Rodrick) Pennywhistle ");

        Assert.Equal("Rod (Rodrick) Pennywhistle", person.Name);
        Assert.Equal(AccountId, person.AccountId);
        Assert.Null(person.CompanyId);
        Assert.Equal(RelationshipStatus.Lead, person.Status);
        Assert.Equal(Source.Other, person.Source);
        Assert.False(person.DoNotContact);
        Assert.Empty(person.Tags);
    }

    [Fact]
    public void Create_guards_account_name_company_and_enums()
    {
        Assert.Throws<DomainException>(() => Person.Create(Guid.Empty, "Ana"));
        Assert.Throws<DomainException>(() => Person.Create(AccountId, " "));
        Assert.Throws<DomainException>(() => Person.Create(AccountId, new string('a', Person.NameMaxLength + 1)));
        Assert.Throws<DomainException>(() => Person.Create(AccountId, "Ana", companyId: Guid.Empty));
        Assert.Throws<DomainException>(() => Person.Create(AccountId, "Ana", status: (RelationshipStatus)0));
        Assert.Throws<DomainException>(() => Person.Create(AccountId, "Ana", source: (Source)0));
    }

    [Fact]
    public void UpdateDetails_sets_trimmed_values_and_clears_blanks()
    {
        var person = Person.Create(AccountId, "Ana");

        person.UpdateDetails(" Ana Silva ", " Owner ", " ana@example.test ", " 704-555-0101 ", " https://linkedin.com/in/sample-ana ", Source.LinkedIn);

        Assert.Equal("Ana Silva", person.Name);
        Assert.Equal("Owner", person.Title);
        Assert.Equal("ana@example.test", person.Email);
        Assert.Equal("704-555-0101", person.Phone);
        Assert.Equal("https://linkedin.com/in/sample-ana", person.LinkedInUrl);
        Assert.Equal(Source.LinkedIn, person.Source);

        person.UpdateDetails("Ana Silva", "", null, " ", null, Source.LinkedIn);

        Assert.Null(person.Title);
        Assert.Null(person.Email);
        Assert.Null(person.Phone);
        Assert.Null(person.LinkedInUrl);
    }

    [Fact]
    public void UpdateDetails_rejects_a_blank_name_and_changes_nothing()
    {
        var person = Person.Create(AccountId, "Ana");
        person.UpdateDetails("Ana", "Owner", null, null, null, Source.Website);

        Assert.Throws<DomainException>(() => person.UpdateDetails(" ", "CEO", null, null, null, Source.Ad));

        Assert.Equal("Ana", person.Name);
        Assert.Equal("Owner", person.Title);
        Assert.Equal(Source.Website, person.Source);
    }

    [Fact]
    public void MoveToCompany_and_RemoveFromCompany()
    {
        var person = Person.Create(AccountId, "Ana");
        var companyId = Guid.CreateVersion7();

        person.MoveToCompany(companyId);
        Assert.Equal(companyId, person.CompanyId);

        person.RemoveFromCompany();
        Assert.Null(person.CompanyId);

        Assert.Throws<DomainException>(() => person.MoveToCompany(Guid.Empty));
    }

    [Fact]
    public void ChangeStatus_sets_a_defined_status_only()
    {
        var person = Person.Create(AccountId, "Ana");

        person.ChangeStatus(RelationshipStatus.Customer);
        Assert.Equal(RelationshipStatus.Customer, person.Status);

        Assert.Throws<DomainException>(() => person.ChangeStatus((RelationshipStatus)0));
    }

    [Fact]
    public void SetDoNotContact_toggles()
    {
        var person = Person.Create(AccountId, "Ana");

        person.SetDoNotContact(true);
        Assert.True(person.DoNotContact);

        person.SetDoNotContact(false);
        Assert.False(person.DoNotContact);
    }

    [Fact]
    public void SetTags_normalizes()
    {
        var person = Person.Create(AccountId, "Ana");

        person.SetTags(["VIP", " vip ", ""]);

        Assert.Equal(["vip"], person.Tags);
    }

    // --- Effective status and Do Not Contact ---

    [Fact]
    public void EffectiveStatus_is_the_persons_own_when_there_is_no_company()
    {
        var person = Person.Create(AccountId, "Ana", status: RelationshipStatus.Customer);

        Assert.Equal(RelationshipStatus.Customer, person.EffectiveStatus(null));
    }

    [Fact]
    public void EffectiveStatus_is_the_companys_when_linked()
    {
        var company = Company.Create(AccountId, "Acme", RelationshipStatus.PastCustomer);
        var person = Person.Create(AccountId, "Ana", company.Id, RelationshipStatus.Lead);

        Assert.Equal(RelationshipStatus.PastCustomer, person.EffectiveStatus(company));

        company.ChangeStatus(RelationshipStatus.Customer);
        Assert.Equal(RelationshipStatus.Customer, person.EffectiveStatus(company));
    }

    [Fact]
    public void Effective_rules_reject_the_wrong_company()
    {
        var own = Company.Create(AccountId, "Acme");
        var other = Company.Create(AccountId, "Other");
        var linked = Person.Create(AccountId, "Ana", own.Id);
        var solo = Person.Create(AccountId, "Bo");

        Assert.Throws<DomainException>(() => linked.EffectiveStatus(other));
        Assert.Throws<DomainException>(() => linked.EffectiveStatus(null));
        Assert.Throws<DomainException>(() => solo.EffectiveStatus(own));
        Assert.Throws<DomainException>(() => linked.IsEffectivelyDoNotContact(other));
        Assert.Throws<DomainException>(() => solo.IsEffectivelyDoNotContact(own));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    public void IsEffectivelyDoNotContact_when_person_or_company_is_flagged(bool personFlag, bool companyFlag, bool expected)
    {
        var company = Company.Create(AccountId, "Acme");
        company.SetDoNotContact(companyFlag);
        var person = Person.Create(AccountId, "Ana", company.Id);
        person.SetDoNotContact(personFlag);

        Assert.Equal(expected, person.IsEffectivelyDoNotContact(company));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IsEffectivelyDoNotContact_without_a_company_is_the_persons_flag(bool flag)
    {
        var person = Person.Create(AccountId, "Ana");
        person.SetDoNotContact(flag);

        Assert.Equal(flag, person.IsEffectivelyDoNotContact(null));
    }
}

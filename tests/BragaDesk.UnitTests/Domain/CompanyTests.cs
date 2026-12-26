using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;

namespace BragaDesk.UnitTests.Domain;

public sealed class CompanyTests
{
    private static readonly Guid AccountId = Guid.CreateVersion7();

    [Fact]
    public void Create_sets_account_and_trimmed_name()
    {
        var company = Company.Create(AccountId, "  Acme Plumbing  ");

        Assert.Equal(AccountId, company.AccountId);
        Assert.Equal("Acme Plumbing", company.Name);
        Assert.False(company.IsDeleted);
        Assert.Null(company.DeletedUtc);
    }

    [Fact]
    public void Create_defaults_to_a_lead_from_other_with_no_tags_and_contact_allowed()
    {
        var company = Company.Create(AccountId, "Acme");

        Assert.Equal(RelationshipStatus.Lead, company.Status);
        Assert.Equal(Source.Other, company.Source);
        Assert.False(company.DoNotContact);
        Assert.Empty(company.Tags);
    }

    [Fact]
    public void Create_takes_status_and_source()
    {
        var company = Company.Create(AccountId, "Acme", RelationshipStatus.Customer, Source.Referral);

        Assert.Equal(RelationshipStatus.Customer, company.Status);
        Assert.Equal(Source.Referral, company.Source);
    }

    [Fact]
    public void Create_rejects_undefined_enum_values()
    {
        Assert.Throws<DomainException>(() => Company.Create(AccountId, "Acme", (RelationshipStatus)0));
        Assert.Throws<DomainException>(() => Company.Create(AccountId, "Acme", source: (Source)99));
    }

    [Fact]
    public void Create_assigns_a_version_7_id()
    {
        var company = Company.Create(AccountId, "Acme");

        Assert.NotEqual(Guid.Empty, company.Id);
        Assert.Equal(7, company.Id.Version);
    }

    [Fact]
    public void Create_rejects_an_empty_account()
    {
        var ex = Assert.Throws<DomainException>(() => Company.Create(Guid.Empty, "Acme"));
        Assert.Contains("AccountId", ex.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_rejects_a_blank_name(string? name)
    {
        var ex = Assert.Throws<DomainException>(() => Company.Create(AccountId, name!));
        Assert.Contains("Name", ex.Message);
    }

    [Fact]
    public void Create_rejects_a_name_over_the_maximum_length()
    {
        var tooLong = new string('a', Company.NameMaxLength + 1);

        Assert.Throws<DomainException>(() => Company.Create(AccountId, tooLong));
    }

    [Fact]
    public void Create_accepts_a_name_at_the_maximum_length()
    {
        var name = new string('a', Company.NameMaxLength);

        Assert.Equal(name, Company.Create(AccountId, name).Name);
    }

    [Fact]
    public void Rename_trims_and_rejects_blank()
    {
        var company = Company.Create(AccountId, "Acme");

        company.Rename("  Acme Roofing ");
        Assert.Equal("Acme Roofing", company.Name);

        Assert.Throws<DomainException>(() => company.Rename(" "));
        Assert.Equal("Acme Roofing", company.Name);
    }

    [Fact]
    public void UpdateDetails_trims_values_and_turns_blanks_into_null()
    {
        var company = Company.Create(AccountId, "Acme");

        company.UpdateDetails(" acme.example ", " 704-555-0100 ", " hi@acme.example ", " Roofing ", " Mapleton ", " NC ", Source.Website);

        Assert.Equal("acme.example", company.Website);
        Assert.Equal("704-555-0100", company.Phone);
        Assert.Equal("hi@acme.example", company.Email);
        Assert.Equal("Roofing", company.Industry);
        Assert.Equal("Mapleton", company.City);
        Assert.Equal("NC", company.State);
        Assert.Equal(Source.Website, company.Source);

        company.UpdateDetails("", null, "  ", null, null, null, Source.Other);

        Assert.Null(company.Website);
        Assert.Null(company.Phone);
        Assert.Null(company.Email);
        Assert.Null(company.City);
    }

    [Fact]
    public void UpdateDetails_rejects_a_too_long_value_and_changes_nothing()
    {
        var company = Company.Create(AccountId, "Acme");
        company.UpdateDetails("acme.example", null, null, null, null, null, Source.Website);

        Assert.Throws<DomainException>(() => company.UpdateDetails(
            "new.example", new string('9', FieldLengths.Phone + 1), null, null, null, null, Source.Ad));

        Assert.Equal("acme.example", company.Website);
        Assert.Equal(Source.Website, company.Source);
    }

    [Fact]
    public void UpdateDetails_rejects_an_undefined_source()
    {
        var company = Company.Create(AccountId, "Acme");

        Assert.Throws<DomainException>(() => company.UpdateDetails(null, null, null, null, null, null, (Source)0));
    }

    [Fact]
    public void ChangeStatus_sets_a_defined_status_only()
    {
        var company = Company.Create(AccountId, "Acme");

        company.ChangeStatus(RelationshipStatus.PastCustomer);
        Assert.Equal(RelationshipStatus.PastCustomer, company.Status);

        Assert.Throws<DomainException>(() => company.ChangeStatus((RelationshipStatus)42));
        Assert.Equal(RelationshipStatus.PastCustomer, company.Status);
    }

    [Fact]
    public void SetDoNotContact_toggles()
    {
        var company = Company.Create(AccountId, "Acme");

        company.SetDoNotContact(true);
        Assert.True(company.DoNotContact);

        company.SetDoNotContact(false);
        Assert.False(company.DoNotContact);
    }

    [Fact]
    public void SetTags_normalizes()
    {
        var company = Company.Create(AccountId, "Acme");

        company.SetTags([" Roofing ", "roofing", "Juniper County"]);

        Assert.Equal(["roofing", "juniper county"], company.Tags);
    }

    [Fact]
    public void MarkDeleted_soft_deletes_once()
    {
        var company = Company.Create(AccountId, "Acme");
        var first = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);

        company.MarkDeleted(first);
        company.MarkDeleted(first.AddDays(1));

        Assert.True(company.IsDeleted);
        Assert.Equal(first, company.DeletedUtc);
    }

    [Fact]
    public void MarkDeleted_requires_utc()
    {
        var company = Company.Create(AccountId, "Acme");

        Assert.Throws<DomainException>(() => company.MarkDeleted(new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Local)));
    }
}

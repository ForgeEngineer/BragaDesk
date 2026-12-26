using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.IntegrationTests.Persistence;

/// <summary>
/// The whole model saves and reads back on PostgreSQL, with every relationship and every kind of column. Each test
/// makes its own account and reads through that tenant, so the shared run database never leaks other tests' rows in.
/// </summary>
public sealed class DomainModelPersistenceTests
{
    private static readonly DateTime Occurred = new(2026, 12, 15, 14, 30, 0, DateTimeKind.Utc);
    private static readonly DateTime Won = new(2026, 12, 16, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Saves_and_reads_back_every_entity_with_its_links()
    {
        var account = Account.Create("Rivera Sign Shop");
        account.UpdateSettings("America/Chicago", 10, 4, 21);

        var company = Company.Create(account.Id, "Acme Roofing", RelationshipStatus.Customer, Source.Referral);
        company.UpdateDetails("acme.example", "704-555-0100", "hi@acme.example", "Roofing", "Mapleton", "NC", Source.Referral);
        company.SetTags(["Roofing", "Juniper County"]);
        company.SetDoNotContact(true);

        var person = Person.Create(account.Id, "Rod (Rodrick) Pennywhistle", company.Id, source: Source.Import);
        person.UpdateDetails("Rod (Rodrick) Pennywhistle", "Owner", "rod@acme.example", "704-555-0101", "https://linkedin.com/in/sample-rod", Source.Import);
        person.SetTags(["vip"]);

        var deal = Deal.Create(
            account.Id, "Roof inspection contract", company.Id, person.Id, DealStage.ProposalSent,
            value: 12500.75m, expiresOn: new DateOnly(2027, 1, 15), expectedCloseOn: new DateOnly(2027, 1, 31));

        var activity = Activity.Create(
            account.Id, ActivityType.Call, ActivityDirection.Outbound, Occurred, "Talked to Rod, wants a quote by Friday",
            company.Id, person.Id, deal.Id);

        var task = TaskItem.Create(account.Id, "Send quote", new DateOnly(2026, 12, 18), company.Id, person.Id, deal.Id);

        TestDb.Seed(account, company, person, deal, activity, task);

        using var db = TestDb.CreateContext(account.Id);

        var a = db.Accounts.Single(x => x.Id == account.Id);
        Assert.Equal(("America/Chicago", 10, 4, 21), (a.TimeZoneId, a.FollowUpCadenceDays, a.FollowUpMaxAttempts, a.StaleDealDays));

        var c = db.Companies.Single();
        Assert.Equal("Acme Roofing", c.Name);
        Assert.Equal(("acme.example", "704-555-0100", "hi@acme.example"), (c.Website, c.Phone, c.Email));
        Assert.Equal(("Roofing", "Mapleton", "NC"), (c.Industry, c.City, c.State));
        Assert.Equal((RelationshipStatus.Customer, Source.Referral), (c.Status, c.Source));
        Assert.True(c.DoNotContact);
        Assert.Equal(["roofing", "juniper county"], c.Tags);
        // Set by the interceptor; timestamptz reads back as UTC.
        Assert.NotEqual(default, c.CreatedUtc);
        Assert.Equal(DateTimeKind.Utc, c.CreatedUtc.Kind);

        var p = db.People.Single();
        Assert.Equal(company.Id, p.CompanyId);
        Assert.Equal(("Rod (Rodrick) Pennywhistle", "Owner", "https://linkedin.com/in/sample-rod"), (p.Name, p.Title, p.LinkedInUrl));
        Assert.Equal(["vip"], p.Tags);
        Assert.Equal(RelationshipStatus.Customer, p.EffectiveStatus(c));
        Assert.True(p.IsEffectivelyDoNotContact(c));

        var d = db.Deals.Single();
        Assert.Equal((company.Id, person.Id), (d.CompanyId, d.PersonId));
        Assert.Equal(DealStage.ProposalSent, d.Stage);
        Assert.Equal(12500.75m, d.Value);
        Assert.Equal((new DateOnly(2027, 1, 15), new DateOnly(2027, 1, 31)), (d.ExpiresOn!.Value, d.ExpectedCloseOn!.Value));

        var act = db.Activities.Single();
        Assert.Equal((company.Id, person.Id, deal.Id), (act.CompanyId, act.PersonId, act.DealId));
        Assert.Equal((ActivityType.Call, ActivityDirection.Outbound), (act.Type, act.Direction));
        Assert.Equal(Occurred, act.OccurredUtc);

        var t = db.Tasks.Single();
        Assert.Equal((company.Id, person.Id, deal.Id), (t.CompanyId, t.PersonId, t.DealId));
        Assert.Equal(new DateOnly(2026, 12, 18), t.DueOn);
        Assert.False(t.IsCompleted);
    }

    [Fact]
    public void Changes_to_tags_deal_close_and_task_done_are_saved()
    {
        var account = Account.Create("Owner");
        var company = Company.Create(account.Id, "Acme");
        var deal = Deal.Create(account.Id, "Deal", company.Id, null);
        var task = TaskItem.Create(account.Id, "Task", null, dealId: deal.Id);
        TestDb.Seed(account, company, deal, task);

        using (var db = TestDb.CreateContext(account.Id))
        {
            // In-place change of tags must be detected by the value comparer.
            db.Companies.Single().SetTags(["new", "tags"]);
            db.Deals.Single().MarkLost(Won, "Price");
            db.Tasks.Single().Complete(Won);
            db.SaveChanges();
        }

        using (var db = TestDb.CreateContext(account.Id))
        {
            Assert.Equal(["new", "tags"], db.Companies.Single().Tags);
            var d = db.Deals.Single();
            Assert.Equal((DealStage.Lost, "Price"), (d.Stage, d.LostReason));
            Assert.Equal(Won, d.LostUtc);
            Assert.Equal(Won, db.Tasks.Single().CompletedUtc);
        }
    }

    [Fact]
    public void A_personal_task_without_any_link_is_saved()
    {
        var account = Account.Create("Owner");
        var task = TaskItem.Create(account.Id, "Renew business license", new DateOnly(2027, 3, 1));
        TestDb.Seed(account, task);

        using var db = TestDb.CreateContext(account.Id);

        var t = db.Tasks.Single();
        Assert.Equal("Renew business license", t.Title);
        Assert.Equal((null, null, null), (t.CompanyId, t.PersonId, t.DealId));
    }

    [Fact]
    public void A_link_to_a_missing_company_is_rejected_by_the_database()
    {
        var account = Account.Create("Owner");
        TestDb.Seed(account);

        var orphan = Person.Create(account.Id, "Nobody's", companyId: Guid.CreateVersion7());

        Assert.Throws<DbUpdateException>(() => TestDb.Seed(orphan));
    }

    [Fact]
    public void A_company_with_people_cannot_be_hard_deleted_at_the_database()
    {
        var account = Account.Create("Owner");
        var company = Company.Create(account.Id, "Acme");
        TestDb.Seed(account, company, Person.Create(account.Id, "Ana", company.Id));

        using var db = TestDb.CreateContext(account.Id);

        // Restrict, not cascade: raw SQL bypasses the soft-delete interceptor and must still be refused.
        Assert.ThrowsAny<Exception>(() =>
            db.Database.ExecuteSql($"DELETE FROM \"Companies\" WHERE \"Id\" = {company.Id}"));
    }

}

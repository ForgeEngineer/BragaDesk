using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Today;

namespace BragaDesk.UnitTests.Today;

public sealed class SnoozeAndNewContactTests
{
    private readonly TodayScenario _s = new();

    [Fact]
    public void A_snoozed_item_is_away_until_its_day()
    {
        var acme = _s.Company();
        _s.Out(8, acme);
        _s.Snooze(TodayReason.FollowUpDue, until: 3, TodayScenario.Ago(0), acme);

        Assert.Empty(_s.Items());
        Assert.Empty(_s.Items(TodayScenario.Today.AddDays(2)));
        Assert.Equal(["Acme"], _s.Names(TodayScenario.Today.AddDays(3)));
    }

    [Fact]
    public void Something_more_important_brings_it_back_early()
    {
        var acme = _s.Company();
        _s.Out(8, acme);
        _s.Snooze(TodayReason.FollowUpDue, until: 7, TodayScenario.Ago(1), acme);
        _s.In(0, acme);

        Assert.Equal([TodayReason.Replied], _s.Reasons());
    }

    [Theory]
    [InlineData(TodayReason.TaskDueToday, 1, true)] // the same importance, or less, waits
    [InlineData(TodayReason.QuoteExpired, 1, true)]
    [InlineData(TodayReason.DealNeedsAttention, 1, false)]
    public void Only_a_more_important_reason_does(TodayReason snoozed, int until, bool away)
    {
        var acme = _s.Company();
        _s.Task(company: acme);
        _s.Snooze(snoozed, until, TodayScenario.Ago(0), acme);

        Assert.Equal(away, _s.Items().Count == 0);
    }

    [Theory]
    [InlineData(-1, true)] // the reply that was snoozed
    [InlineData(1, false)] // written down after the snooze
    public void A_new_reply_after_a_snoozed_reply_brings_it_back(int recordedHoursAfterSnooze, bool away)
    {
        var acme = _s.Company();
        var snoozedAt = TodayScenario.Ago(1);
        _s.In(2, acme, recorded: snoozedAt.AddHours(recordedHoursAfterSnooze));
        _s.Snooze(TodayReason.Replied, until: 7, snoozedAt, acme);

        Assert.Equal(away, _s.Items().Count == 0);
    }

    [Fact]
    public void A_person_without_a_company_is_snoozed_on_their_own()
    {
        var (ana, ben) = (_s.Person("Ana"), _s.Person("Ben"));
        _s.Out(8, person: ana).Out(8, person: ben);
        _s.Snooze(TodayReason.FollowUpDue, 1, TodayScenario.Ago(0), person: ana);

        Assert.Equal(["Ben"], _s.Names());
    }

    [Fact]
    public void A_skipped_new_contact_who_writes_is_back()
    {
        var acme = _s.Company();
        _s.Snooze(TodayReason.NewContact, AccountDefaults.SkipNewContactDays, TodayScenario.Ago(1), acme);
        _s.In(0, acme);

        Assert.Equal([TodayReason.Replied], _s.Reasons());
    }

    [Fact]
    public void A_snooze_is_for_one_company_or_one_person()
    {
        var (account, id) = (Guid.NewGuid(), Guid.NewGuid());
        var at = TodayScenario.Ago(0);
        Assert.Throws<DomainException>(() => Snooze.Create(account, id, id, TodayReason.Replied, TodayScenario.Today, at));
        Assert.Throws<DomainException>(() => Snooze.Create(account, null, null, TodayReason.Replied, TodayScenario.Today, at));
        Assert.Throws<DomainException>(() => Snooze.Create(account, id, null, 0, TodayScenario.Today, at));

        var snooze = Snooze.Create(account, id, null, TodayReason.Replied, TodayScenario.Today.AddDays(3), at);
        snooze.End(TodayScenario.Today);
        Assert.Equal(TodayScenario.Today, snooze.UntilOn);
    }

    // ---- The daily number ----

    private int FirstContacts(DateOnly? day = null) => TodayEngine.FirstContactsOn(day ?? TodayScenario.Today, _s.Settings, _s.Facts);

    [Fact]
    public void Only_companies_we_contacted_for_the_first_time_today_count()
    {
        _s.Out(0, _s.Company("New today"));
        var viaPerson = _s.Company("New today, through Mike");
        _s.Out(0, person: _s.Person(company: viaPerson));
        var twice = _s.Company("Called twice today");
        _s.Out(0, twice, hour: 9).Out(0, twice, hour: 15);
        _s.Out(3, _s.Company("Earlier"));
        var again = _s.Company("Again");
        _s.Out(5, again).Out(0, again);
        var theyDid = _s.Company("They wrote first");
        _s.In(0, theyDid, hour: 9).Out(0, theyDid, hour: 10);
        _s.Out(0, person: _s.Person("No company"));

        Assert.Equal(3, FirstContacts());
    }

    [Fact]
    public void The_day_is_the_accounts_day()
    {
        // 11:59 pm and midnight in New York.
        _s.Log(ActivityDirection.Outbound, TodayScenario.Utc("2026-12-16T04:59:00Z"), _s.Company());
        _s.Log(ActivityDirection.Outbound, TodayScenario.Utc("2026-12-16T05:00:00Z"), _s.Company());

        Assert.Equal((1, 1), (FirstContacts(TodayScenario.Today.AddDays(-1)), FirstContacts()));
    }

    [Fact]
    public void Only_leads_never_contacted_and_not_already_here_are_suggested()
    {
        var fresh = _s.Company("Fresh");
        _s.Log(ActivityDirection.Internal, TodayScenario.Ago(5), fresh, imported: true); // an import note is not contact
        _s.Log(ActivityDirection.Internal, TodayScenario.Ago(5), fresh);
        _s.Out(1, _s.Company("Called"));
        _s.In(1, _s.Company("Wrote"));
        _s.Out(1, person: _s.Person(company: _s.Company("Called someone there")));
        _s.Company("Stop", doNotContact: true);
        _s.Company("Not a fit", RelationshipStatus.NotInterested);
        _s.Company("Customer", RelationshipStatus.Customer);
        _s.Task(company: _s.Company("On the list"));
        _s.Snooze(TodayReason.NewContact, 30, TodayScenario.Ago(0), _s.Company("Skipped"));
        var back = _s.Company("Skipped until today");
        _s.Snooze(TodayReason.NewContact, 0, TodayScenario.Ago(30), back);

        Assert.Equal([fresh, back], TodayEngine.NewContacts(TodayScenario.Today, _s.Settings, _s.Facts, _s.Items()));
    }

    // ---- Settings ----

    [Theory]
    [InlineData(0)]
    [InlineData(25)]
    public void The_daily_number_and_the_focus_tags_are_settings(int daily)
    {
        var account = Account.Create("Mine");
        Assert.Equal(5, account.DailyNewContacts);
        Assert.Empty(account.FocusTags);

        account.UpdateNewContacts(daily, [" Juniper County ", "juniper county", ""]);

        Assert.Equal(daily, account.DailyNewContacts);
        Assert.Equal(["juniper county"], account.FocusTags);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(26)]
    public void A_daily_number_out_of_range_changes_nothing(int daily)
    {
        var account = Account.Create("Mine");

        Assert.Throws<DomainException>(() => account.UpdateNewContacts(daily, ["x"]));
        Assert.Equal(5, account.DailyNewContacts);
        Assert.Empty(account.FocusTags);
    }

    [Fact]
    public void The_postal_address_is_optional_and_keeps_its_lines()
    {
        var account = Account.Create("Mine");
        account.SetPostalAddress(" 1 Main St\r\nMapleton, NC 28000 ");
        Assert.Equal("1 Main St\nMapleton, NC 28000", account.PostalAddress);

        account.SetPostalAddress("  ");
        Assert.Null(account.PostalAddress);
        Assert.Throws<DomainException>(() => account.SetPostalAddress(new string('x', Account.PostalAddressMaxLength + 1)));
    }
}

using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Today;

namespace BragaDesk.UnitTests.Today;

/// <summary>Each reason: when it applies, when it stops, and what it says.</summary>
public sealed class TodayReasonTests
{
    private readonly TodayScenario _s = new();

    // ---- 1. They replied ----

    [Fact]
    public void A_reply_after_our_message_needs_an_answer()
    {
        var acme = _s.Company();
        var mike = _s.Person("Mike Jones", acme);
        _s.Out(3, acme).In(1, person: mike);

        Assert.Equal([TodayReason.Replied], _s.Reasons());
        Assert.Equal("Mike Jones replied yesterday", _s.Text());
        Assert.Equal(mike, _s.Items()[0].Top.PersonId);
    }

    [Fact]
    public void Someone_who_writes_first_contacted_you()
    {
        _s.In(0, _s.Company());

        Assert.Equal("They contacted you today", _s.Text());
    }

    [Fact]
    public void Answering_a_reply_takes_it_off_the_list()
    {
        var acme = _s.Company();
        _s.Out(3, acme).In(1, acme).Out(0, acme);

        Assert.Empty(_s.Items());
    }

    [Theory]
    [InlineData(-2, true)] // planned before they replied: it says nothing about the reply
    [InlineData(0, false)] // planned together with logging the reply
    [InlineData(1, false)]
    public void Only_a_task_planned_after_the_reply_covers_it(int hoursAfter, bool stillThere)
    {
        var acme = _s.Company();
        var reply = TodayScenario.Ago(1);
        _s.In(1, acme);
        _s.Task(due: 5, company: acme, created: reply.AddHours(hoursAfter));

        Assert.Equal(stillThere, _s.Items().Count == 1);
    }

    [Fact]
    public void A_reply_at_the_same_moment_as_our_message_is_an_answer_to_it()
    {
        var acme = _s.Company();
        _s.In(1, acme).Out(1, acme);

        Assert.Equal([TodayReason.Replied], _s.Reasons());
    }

    // ---- 2. Quote expired or expires today ----

    [Theory]
    [InlineData(0, "The quote for “Roof” expires today")]
    [InlineData(-1, "The quote for “Roof” expired yesterday")]
    [InlineData(-3, "The quote for “Roof” expired 3 days ago")]
    public void An_open_deals_quote_that_ran_out_needs_you(int expires, string text)
    {
        var acme = _s.Company();
        var deal = _s.Deal(company: acme, expires: TodayScenario.Today.AddDays(expires));
        _s.Task(due: 5, deal: deal);

        Assert.Equal([TodayReason.QuoteExpired], _s.Reasons());
        Assert.Equal(text, _s.Text());
    }

    [Theory]
    [InlineData(DealStage.ProposalSent, 1)] // tomorrow
    [InlineData(DealStage.Lost, -1)]
    [InlineData(DealStage.Won, -1)]
    public void A_later_date_or_a_closed_deal_does_not(DealStage stage, int expires)
    {
        var deal = _s.Deal(company: _s.Company(), stage: stage, expires: TodayScenario.Today.AddDays(expires), won: stage == DealStage.Won ? 1 : null);
        _s.Task(due: 5, deal: deal);

        Assert.Empty(_s.Items());
    }

    // ---- 3 and 4. Tasks ----

    [Theory]
    [InlineData(-4, TodayReason.TaskOverdue, "“Send the quote” was due 4 days ago")]
    [InlineData(-1, TodayReason.TaskOverdue, "“Send the quote” was due yesterday")]
    [InlineData(0, TodayReason.TaskDueToday, "“Send the quote” is due today")]
    public void A_task_is_overdue_or_due_today(int due, TodayReason reason, string text)
    {
        var task = _s.Task(due: due, company: _s.Company());

        Assert.Equal([reason], _s.Reasons());
        Assert.Equal((text, task), (_s.Text(), _s.Items()[0].Top.TaskId));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(null)]
    public void A_later_task_and_one_without_a_date_wait(int? due)
    {
        _s.Task(due: due, company: _s.Company());

        Assert.Empty(_s.Items());
    }

    // ---- 5. Won deals ----

    [Fact]
    public void A_won_deal_without_a_task_asks_for_the_first_step()
    {
        _s.Deal(company: _s.Company(), stage: DealStage.Won, won: 1, value: 4800);

        Assert.Equal([TodayReason.DealWon], _s.Reasons());
        Assert.Equal("You won “Roof” yesterday. Schedule the first step.", _s.Text());
    }

    [Fact]
    public void A_won_deal_is_quiet_once_the_first_step_is_planned_or_done_or_the_win_is_old()
    {
        var planned = _s.Deal(company: _s.Company("Planned"), stage: DealStage.Won, won: 2);
        _s.Task(due: 9, deal: planned);
        var onCompany = _s.Company("Planned on the company");
        _s.Deal(company: onCompany, stage: DealStage.Won, won: 2);
        _s.Task(due: 9, company: onCompany, created: TodayScenario.Ago(1));
        _s.Deal(company: _s.Company("Done"), stage: DealStage.Won, won: 2, firstStepDone: true);
        _s.Deal(company: _s.Company("Old"), stage: DealStage.Won, won: TodayEngine.WonWithinDays + 1);
        Assert.Empty(_s.Items());

        _s.Deal(company: _s.Company("Last day"), stage: DealStage.Won, won: TodayEngine.WonWithinDays);
        Assert.Equal(["Last day"], _s.Names());
    }

    [Fact]
    public void An_older_task_of_the_company_is_not_the_first_step()
    {
        var acme = _s.Company();
        _s.Deal(company: acme, stage: DealStage.Won, won: 2);
        _s.Task(due: 9, company: acme, created: TodayScenario.Ago(10));

        Assert.Equal([TodayReason.DealWon], _s.Reasons());
    }

    // ---- 6. Follow-up due ----

    [Theory]
    [InlineData(6, false)]
    [InlineData(7, true)]
    [InlineData(8, true)]
    public void A_follow_up_is_due_after_the_accounts_days(int days, bool due)
    {
        _s.Out(days, _s.Company());

        Assert.Equal(due, _s.Items().Count == 1);
    }

    [Fact]
    public void A_follow_up_says_how_long_and_how_many_tries()
    {
        var acme = _s.Company();
        _s.Out(15, acme).Out(8, acme);

        Assert.Equal([TodayReason.FollowUpDue], _s.Reasons());
        Assert.Equal("No reply in 8 days, 2 tries so far", _s.Text());
    }

    [Fact]
    public void One_try_is_singular()
    {
        _s.Settings = _s.Settings with { FollowUpCadenceDays = 1 };
        _s.Out(1, _s.Company());

        Assert.Equal("No reply in 1 day, 1 try so far", _s.Text());
    }

    [Theory]
    [InlineData(3)]
    [InlineData(null)]
    public void An_open_task_covers_the_follow_up(int? due)
    {
        var acme = _s.Company();
        _s.Out(8, acme);
        _s.Task(due: due, company: acme);

        Assert.Empty(_s.Items());
    }

    [Fact]
    public void A_reply_starts_the_count_again()
    {
        var acme = _s.Company();
        _s.Out(40, acme).Out(33, acme).Out(26, acme).In(20, acme).Out(8, acme);

        Assert.Equal([TodayReason.FollowUpDue], _s.Reasons());
        Assert.Equal("No reply in 8 days, 1 try so far", _s.Text());
    }

    [Fact]
    public void Days_are_counted_on_the_accounts_calendar()
    {
        // 11 pm on December 8 in New York is already December 9 in UTC.
        _s.Log(ActivityDirection.Outbound, TodayScenario.Utc("2026-12-09T04:00:00Z"), _s.Company());

        Assert.Equal("No reply in 8 days, 1 try so far", _s.Text());
    }

    [Fact]
    public void A_companys_contact_is_with_it_its_people_and_its_deals()
    {
        var acme = _s.Company();
        var mike = _s.Person(company: acme);
        var deal = _s.Deal(company: acme, stage: DealStage.Lost);
        _s.Out(22, acme).Out(15, person: mike).Out(8, deal: deal);

        Assert.Equal("No reply in 8 days after 3 tries. Try later or let it go?", _s.Text());
    }

    [Fact]
    public void One_activity_linked_to_all_three_is_one_try()
    {
        var acme = _s.Company();
        _s.Out(8, acme, _s.Person(company: acme), _s.Deal(company: acme, stage: DealStage.Lost));

        Assert.Equal("No reply in 8 days, 1 try so far", _s.Text());
    }

    // ---- 7. Open deals ----

    [Fact]
    public void An_open_deal_without_a_next_step_needs_one()
    {
        _s.Deal(company: _s.Company());

        Assert.Equal([TodayReason.DealNeedsAttention], _s.Reasons());
        Assert.Equal("“Roof” has no next step", _s.Text());
    }

    [Theory]
    [InlineData(13, false)]
    [InlineData(14, true)]
    public void An_open_deal_where_nothing_happens_goes_stale(int quietDays, bool stale)
    {
        var acme = _s.Company();
        var deal = _s.Deal(company: acme, changed: 60);
        _s.Log(ActivityDirection.Internal, TodayScenario.Ago(quietDays), acme); // a note is work on the deal too
        _s.Task(due: 5, deal: deal);

        Assert.Equal(stale ? ["Nothing new on “Roof” for 14 days"] : [], _s.Items().Select(i => i.Top.Text));
    }

    [Fact]
    public void Changing_the_deal_counts_and_another_deals_activity_does_not()
    {
        var acme = _s.Company();
        var other = _s.Deal("Gutters", acme, changed: 0);
        var roof = _s.Deal("Roof", acme, changed: 20);
        _s.Task(due: 5, deal: other);
        _s.Task(due: 5, deal: roof);
        _s.Log(ActivityDirection.Internal, TodayScenario.Ago(1), deal: other);

        Assert.Equal("Nothing new on “Roof” for 20 days", _s.Text());
    }

    [Fact]
    public void Both_problems_are_one_sentence()
    {
        _s.Deal(company: _s.Company(), changed: 20);

        Assert.Equal("“Roof” has no next step, and nothing new for 20 days", _s.Text());
    }

    // ---- 8. All attempts made ----

    [Fact]
    public void After_the_last_attempt_it_asks_to_try_later_or_let_go()
    {
        var acme = _s.Company();
        _s.Out(24, acme).Out(17, acme).Out(10, acme);

        Assert.Equal([TodayReason.NoReplyAfterAllAttempts], _s.Reasons());
        Assert.Equal("No reply in 10 days after 3 tries. Try later or let it go?", _s.Text());
    }

    [Fact]
    public void The_last_attempt_gets_its_days_to_be_answered_too()
    {
        var acme = _s.Company();
        _s.Out(17, acme).Out(10, acme).Out(3, acme);

        Assert.Empty(_s.Items());
    }

    // ---- What never counts ----

    [Fact]
    public void Import_notes_never_count_as_contact()
    {
        var acme = _s.Company();
        _s.Log(ActivityDirection.Internal, TodayScenario.Ago(30), acme, imported: true);
        Assert.Empty(_s.Items());
        Assert.Equal(0, TodayEngine.FirstContactsOn(TodayScenario.Today.AddDays(-30), _s.Settings, _s.Facts));

        // Not even next to real contact: it neither answers nor adds a try.
        _s.Out(8, acme).Log(ActivityDirection.Internal, TodayScenario.Ago(2), acme, imported: true);
        Assert.Equal("No reply in 8 days, 1 try so far", _s.Text());
    }

    [Fact]
    public void An_imported_row_is_not_contact_whatever_its_direction()
    {
        var acme = _s.Company();
        _s.Log(ActivityDirection.Outbound, TodayScenario.Ago(8), acme, imported: true)
            .Log(ActivityDirection.Inbound, TodayScenario.Ago(8), acme, imported: true);

        Assert.Empty(_s.Items());
        Assert.Equal(0, TodayWeek.From(TodayScenario.Today.AddDays(-8), _s.Settings.TimeZoneId, _s.Facts.Activities, []).Touches);
    }

    [Fact]
    public void Our_own_notes_are_not_contact()
    {
        _s.Log(ActivityDirection.Internal, TodayScenario.Ago(8), _s.Company());

        Assert.Empty(_s.Items());
    }

    // ---- Do Not Contact and Not interested ----

    [Theory]
    [InlineData(true, RelationshipStatus.Lead)]
    [InlineData(false, RelationshipStatus.NotInterested)]
    public void Closed_doors_keep_only_the_tasks_the_user_wrote(bool doNotContact, RelationshipStatus status)
    {
        var acme = _s.Company("Acme", status, doNotContact);
        _s.Out(8, acme).In(1, acme);
        _s.Deal(company: acme, expires: TodayScenario.Today, value: 900);
        _s.Task("Follow up with Acme", due: -1, company: acme, followUp: true);
        Assert.Empty(_s.Items());

        _s.Task("Send the final invoice", company: acme);
        var item = Assert.Single(_s.Items());
        Assert.Equal(["“Send the final invoice” is due today"], item.Reasons.Select(r => r.Text));
        Assert.Equal((null, doNotContact), (item.OpenValue, item.DoNotContact));
    }

    [Fact]
    public void One_person_who_opted_out_does_not_silence_their_company()
    {
        var acme = _s.Company();
        var mike = _s.Person(company: acme, doNotContact: true);
        _s.In(1, person: mike);
        _s.Deal("Mike's", acme, mike);
        _s.Task("Follow up with Mike", due: -1, person: mike, followUp: true);
        Assert.Empty(_s.Items());

        _s.Out(8, acme);
        Assert.Equal([TodayReason.FollowUpDue], _s.Reasons());
    }

    // ---- Read from the mailbox ----

    [Fact]
    public void An_automatic_reply_is_not_a_reply_and_the_follow_up_stays()
    {
        var acme = _s.Company();
        _s.Out(8, acme).Log(ActivityDirection.Inbound, TodayScenario.Ago(7), acme, noContact: true);

        Assert.Equal([TodayReason.FollowUpDue], _s.Reasons());
    }

    [Fact]
    public void An_email_that_came_back_is_not_a_try_and_the_address_is_shown()
    {
        var acme = _s.Company("Cobblewick");
        _s.Person("Andrea", acme, emailFailed: 7);
        _s.Log(ActivityDirection.Outbound, TodayScenario.Ago(8), acme, noContact: true);

        Assert.Equal([TodayReason.AddressFails], _s.Reasons());
        Assert.Equal("This address doesn't work: your email to Andrea came back", _s.Text());

        _s.Out(3, acme); // reached some other way
        Assert.Empty(_s.Items());
    }

    [Fact]
    public void The_reminder_made_with_an_email_that_came_back_does_not_hide_it_but_a_task_of_the_user_does()
    {
        var acme = _s.Company("Cobblewick", emailFailed: 2);
        _s.Task("Follow up with Andrea", due: 5, company: acme, followUp: true, created: TodayScenario.Ago(1));
        Assert.Equal([TodayReason.AddressFails], _s.Reasons());

        _s.Task("Look for the right address", due: 5, company: acme, created: TodayScenario.Ago(1));
        Assert.Empty(_s.Items());
    }

    [Fact]
    public void A_failing_address_comes_after_the_tasks_of_the_day_and_not_for_do_not_contact()
    {
        var acme = _s.Company("Cobblewick", emailFailed: 1);
        _s.Task(company: acme);
        _s.Deal(company: acme);
        _s.Company("Stop", doNotContact: true, emailFailed: 1);

        Assert.Equal([TodayReason.TaskDueToday, TodayReason.AddressFails, TodayReason.DealNeedsAttention], _s.Reasons());
    }

    [Fact]
    public void A_person_without_a_company_has_their_own_status()
    {
        _s.Out(8, person: _s.Person("Gone", status: RelationshipStatus.NotInterested));
        _s.Out(8, person: _s.Person("Stop", doNotContact: true));
        _s.Out(8, person: _s.Person("Ana"));

        Assert.Equal(["Ana"], _s.Names());
    }
}

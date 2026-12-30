using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using static BragaDesk.UnitTests.Today.TodayScenario;

namespace BragaDesk.UnitTests.Today;

/// <summary>"No reply needed": what it takes off Today, what it leaves, and what brings them back.</summary>
public sealed class NoReplyNeededTests
{
    private static readonly DateTime Pressed = Ago(0, 13), Later = Ago(0, 14);

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // they contacted us first
    public void The_reply_goes_away_and_undo_brings_back_the_same_item(bool wroteFirst)
    {
        var s = new TodayScenario();
        var acme = s.Company();
        if (wroteFirst)
        {
            s.Out(5, acme);
        }

        s.In(1, acme);
        var before = s.Items();

        Assert.Equal(1, s.NoReplyNeeded(s.Shown, Pressed, acme));
        Assert.Empty(s.Items());

        s.Undo(Pressed, acme);
        Assert.Equal(before[0].Reasons, Assert.Single(s.Items()).Reasons);
    }

    [Fact]
    public void A_person_without_a_company_too()
    {
        var s = new TodayScenario();
        var mike = s.Person();
        s.In(0, person: mike);
        s.NoReplyNeeded(s.Shown, Pressed, person: mike);
        Assert.Empty(s.Items());
    }

    [Fact]
    public void A_later_message_brings_them_back()
    {
        var s = new TodayScenario();
        var acme = s.Company();
        s.Out(5, acme).In(1, acme);
        s.NoReplyNeeded(s.Shown, Pressed, acme);
        s.In(0, acme, hour: 15);
        Assert.Equal("They replied today", s.Text());
    }

    [Fact]
    public void It_covers_everybody_at_the_company_up_to_the_message_shown()
    {
        var s = new TodayScenario();
        var acme = s.Company();
        var (ana, mike) = (s.Person("Ana", acme), s.Person("Mike", acme));
        var deal = s.Deal(company: acme);
        s.Task(due: 9, deal: deal);
        s.Out(5, acme).In(3, person: ana).In(2, person: mike).In(1, deal: deal);
        Assert.Equal(3, s.NoReplyNeeded(s.Shown, Pressed, acme));
        Assert.Empty(s.Items());
    }

    [Fact]
    public void A_message_that_arrived_after_the_page_was_read_still_shows()
    {
        var s = new TodayScenario();
        var acme = s.Company();
        s.Out(5, acme).In(1, acme);
        var (shown, first) = (s.Shown, s.LastMessage);
        s.In(0, acme);
        var second = s.LastMessage;

        Assert.Equal(1, s.NoReplyNeeded(shown, Pressed, acme));

        Assert.Equal("They replied today", s.Text());
        Assert.Equal((false, true), (s.Waits(first), s.Waits(second)));
    }

    [Fact]
    public void Also_when_it_happened_earlier_and_was_only_written_down_later()
    {
        var s = new TodayScenario();
        var acme = s.Company();
        s.Out(5, acme).In(1, acme);
        var shown = s.Shown;
        s.In(3, acme, recorded: Ago(0)); // a call somebody logged two days late
        s.NoReplyNeeded(shown, Pressed, acme);
        Assert.Equal("They replied 3 days ago", s.Text());

        // Now it was shown, so it is covered too.
        s.NoReplyNeeded(s.Shown, Later, acme);
        Assert.Empty(s.Items());
    }

    [Fact]
    public void One_press_is_enough_when_the_late_note_was_already_on_the_page()
    {
        var s = new TodayScenario();
        var acme = s.Company();
        s.Out(5, acme).In(1, acme).In(3, acme, recorded: Ago(0));
        Assert.Equal(2, s.NoReplyNeeded(s.Shown, Pressed, acme));
        Assert.Empty(s.Items());
    }

    [Fact]
    public void Two_messages_found_at_the_same_moment_are_still_two()
    {
        var s = new TodayScenario();
        var acme = s.Company();
        s.Out(5, acme).In(2, acme, recorded: Ago(0));
        var first = s.LastMessage;
        s.In(1, acme, recorded: Ago(0));

        s.NoReplyNeeded(first, Pressed, acme); // from the window with the first one
        Assert.Equal("They replied yesterday", s.Text());
    }

    [Fact]
    public void Other_reasons_stay_and_the_next_one_comes_first()
    {
        var s = new TodayScenario();
        var acme = s.Company(emailFailed: 1);
        s.Deal(company: acme, expires: TodayScenario.Today);
        s.Task(due: 0, company: acme);
        s.Out(5, acme).In(2, acme);
        Assert.Equal([TodayReason.Replied, TodayReason.QuoteExpired, TodayReason.TaskDueToday, TodayReason.AddressFails, TodayReason.DealNeedsAttention], s.Reasons());
        s.NoReplyNeeded(s.Shown, Pressed, acme);
        Assert.Equal([TodayReason.QuoteExpired, TodayReason.TaskDueToday, TodayReason.AddressFails, TodayReason.DealNeedsAttention], s.Reasons());
    }

    [Fact]
    public void Nobody_waits_for_a_reply_that_came()
    {
        var s = new TodayScenario();
        var acme = s.Company();
        s.Out(30, acme).Out(20, acme).Out(12, acme).In(11, acme);
        s.NoReplyNeeded(s.Shown, Pressed, acme);
        Assert.Empty(s.Items());
        Assert.Empty(s.Items(TodayScenario.Today.AddDays(60)));
    }

    [Fact]
    public void What_we_send_afterwards_follows_the_normal_rules_and_starts_counting_again()
    {
        var s = new TodayScenario();
        var acme = s.Company();
        s.Out(30, acme).Out(20, acme).In(19, acme);
        s.NoReplyNeeded(s.Shown, Pressed, acme);
        s.Out(8, acme);
        Assert.Equal("No reply in 8 days, 1 try so far", s.Text());
    }

    [Fact]
    public void It_is_no_contact_no_try_and_no_touch()
    {
        var s = new TodayScenario();
        var acme = s.Company();
        s.Out(1, acme).In(0, acme);
        var week = s.Week();
        s.NoReplyNeeded(s.Shown, Pressed, acme);
        Assert.Equal(week, s.Week());
    }

    [Fact]
    public void Only_what_still_waits_is_marked_and_a_second_press_changes_nothing()
    {
        var s = new TodayScenario();
        var acme = s.Company();
        s.In(9, acme).Out(5, acme).In(1, acme); // the first one was answered
        var shown = s.Shown;
        Assert.Equal(1, s.NoReplyNeeded(shown, Pressed, acme));
        Assert.Equal(0, s.NoReplyNeeded(shown, Later, acme));
        s.Undo(Later, acme);
        Assert.Empty(s.Items());
    }

    [Fact]
    public void Undo_takes_back_one_press_and_not_the_one_before()
    {
        var s = new TodayScenario();
        var acme = s.Company();
        s.In(3, acme);
        var first = s.LastMessage;
        s.NoReplyNeeded(s.Shown, Pressed, acme);
        s.In(0, acme);
        var second = s.LastMessage;
        s.NoReplyNeeded(s.Shown, Later, acme);
        s.Undo(Later, acme);
        Assert.Equal((false, true), (s.Waits(first), s.Waits(second)));
    }

    [Fact]
    public void A_message_of_somebody_else_is_not_theirs()
    {
        var s = new TodayScenario();
        var (acme, birch) = (s.Company(), s.Company("Birch"));
        s.In(1, acme).In(1, birch);
        Assert.Null(TodayEngineUpTo(s, acme, s.LastMessage));
    }

    [Fact]
    public void A_message_waits_only_while_Today_would_say_so()
    {
        var s = new TodayScenario();
        var (planned, stopped, lost) = (s.Company("Planned"), s.Company("Stopped", doNotContact: true), s.Company("Lost", RelationshipStatus.NotInterested));
        foreach (var company in new[] { planned, stopped, lost })
        {
            s.In(1, company);
            s.Task(due: 5, company: company, created: company == planned ? Ago(0) : Ago(9));
            Assert.False(s.Waits(s.LastMessage));
        }
    }

    [Fact]
    public void It_takes_a_snoozed_reply_off_as_well()
    {
        var s = new TodayScenario();
        var acme = s.Company();
        s.In(1, acme);
        var shown = s.LastMessage;
        s.Snooze(TodayReason.Replied, 3, Ago(0), acme);
        Assert.True(s.Waits(shown));
        s.NoReplyNeeded(shown, Pressed, acme);
        Assert.Empty(s.Items(TodayScenario.Today.AddDays(4)));
    }

    [Fact]
    public void The_activity_keeps_who_was_first_and_nothing_else_of_it_changes()
    {
        var (sam, ana, company) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var call = Activity.Create(Guid.NewGuid(), ActivityType.Call, ActivityDirection.Inbound, Ago(1), "Will call again", company);
        call.SayNoReplyNeeded(sam, Pressed);
        call.SayNoReplyNeeded(ana, Later);
        Assert.Equal((Pressed, sam), (call.NoReplyNeededUtc, call.NoReplyNeededByUserId));
        Assert.Equal((ActivityDirection.Inbound, Ago(1), "Will call again", false), (call.Direction, call.OccurredUtc, call.Summary, call.IsNoContact));
        call.TakeBackNoReplyNeeded();
        Assert.Equal((null, null), (call.NoReplyNeededUtc, call.NoReplyNeededByUserId));

        var ours = Activity.Create(Guid.NewGuid(), ActivityType.Call, ActivityDirection.Outbound, Ago(1), "Called", company);
        Assert.Throws<DomainException>(() => ours.SayNoReplyNeeded(sam, Pressed));
    }

    private static IReadOnlyList<Guid>? TodayEngineUpTo(TodayScenario s, Guid company, Guid message) =>
        BragaDesk.Domain.Today.TodayEngine.MessagesUpTo(TodayScenario.Today, s.Settings, s.Facts, new(BragaDesk.Domain.Today.TodaySubjectKind.Company, company), message);
}

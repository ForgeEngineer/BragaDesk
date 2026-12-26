using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Today;

namespace BragaDesk.UnitTests.Today;

/// <summary>One item per company or person, in one exact order.</summary>
public sealed class TodayOrderTests
{
    private readonly TodayScenario _s = new();

    private void EveryReason()
    {
        // Added least important first, so the order cannot come from the input.
        var spent = _s.Company("8 all attempts");
        _s.Out(24, spent).Out(17, spent).Out(10, spent);
        _s.Deal(company: _s.Company("7 deal without a step"));
        _s.Out(8, _s.Company("6 follow-up"));
        _s.Deal(company: _s.Company("5 won"), stage: DealStage.Won, won: 1);
        _s.Task(company: _s.Company("4 due today"));
        _s.Task(due: -1, company: _s.Company("3 overdue"));
        _s.Task(due: 5, deal: _s.Deal(company: _s.Company("2 quote"), expires: TodayScenario.Today));
        _s.In(0, _s.Company("1 replied"));
    }

    [Fact]
    public void The_eight_reasons_come_in_this_order()
    {
        EveryReason();

        var items = _s.Items();
        Assert.Equal(
            ["1 replied", "2 quote", "3 overdue", "4 due today", "5 won", "6 follow-up", "7 deal without a step", "8 all attempts"],
            items.Select(i => i.Name));
        Assert.Equal(Enumerable.Range(1, 8), items.Select(i => (int)i.Top.Reason));
    }

    [Fact]
    public void A_company_is_one_item_with_every_reason_under_it()
    {
        var acme = _s.Company();
        var mike = _s.Person(company: acme);
        _s.Out(9, acme).In(2, person: mike);
        _s.Deal("Roof", acme, expires: TodayScenario.Today, value: 4800);
        _s.Deal("Gutters", person: mike, stage: DealStage.Won, won: 3);
        _s.Task("Call back", due: -2, person: mike);
        _s.Task("Send photos", company: acme);

        Assert.Equal(
            [TodayReason.Replied, TodayReason.QuoteExpired, TodayReason.TaskOverdue, TodayReason.TaskDueToday, TodayReason.DealWon, TodayReason.DealNeedsAttention],
            _s.Reasons());
        Assert.Equal((TodaySubjectKind.Company, acme), (_s.Items()[0].Subject.Kind, _s.Items()[0].Subject.Id));
    }

    [Fact]
    public void Tasks_linked_to_nothing_stand_alone_and_people_without_a_company_are_their_own()
    {
        _s.Task("Renew the license");
        _s.Task("Pay the insurance");
        var ana = _s.Person("Ana");
        _s.Task("Call Ana", person: ana);
        _s.Task("Write to Ana", person: ana);

        Assert.Equal(["Ana", "Pay the insurance", "Renew the license"], _s.Names());
        Assert.Equal([2, 1, 1], _s.Items().Select(i => i.Reasons.Count));
        Assert.Equal(TodaySubjectKind.Task, _s.Items()[1].Subject.Kind);
    }

    [Fact]
    public void A_deals_task_belongs_to_whoever_the_deal_is_with()
    {
        var acme = _s.Company();
        _s.Task(deal: _s.Deal(person: _s.Person(company: acme)));

        Assert.Equal(["Acme"], _s.Names());
    }

    [Fact]
    public void Links_to_deleted_records_are_no_links()
    {
        _s.Task("Orphan", company: Guid.NewGuid(), deal: Guid.NewGuid());
        _s.Out(8, Guid.NewGuid());

        Assert.Equal(["Orphan"], _s.Names());
        Assert.Equal(TodaySubjectKind.Task, _s.Items()[0].Subject.Kind);
    }

    [Fact]
    public void Ties_go_to_the_higher_value_then_the_oldest_date_then_the_name()
    {
        void Overdue(string name, int due, decimal? value)
        {
            var company = _s.Company(name);
            var deal = _s.Deal(company: company, value: value);
            _s.Task(due: due, deal: deal);
        }

        Overdue("bravo", -2, null);
        Overdue("Alpha", -2, null);
        Overdue("Charlie", -2, null);
        Overdue("Zulu, oldest", -9, null);
        Overdue("Small", -1, 100);
        Overdue("Big", -1, 5000);
        Overdue("Free", -9, 0);

        Assert.Equal(["Big", "Small", "Free", "Zulu, oldest", "Alpha", "bravo", "Charlie"], _s.Names());
    }

    [Fact]
    public void Values_are_added_up_per_company_and_a_reason_still_beats_money()
    {
        var two = _s.Company("Two deals");
        _s.Deal("A", two, value: 600);
        _s.Deal("B", two, value: 600);
        _s.Deal("C", _s.Company("One deal"), value: 1000);
        _s.Task(company: _s.Company("No money, due today"));

        Assert.Equal(["No money, due today", "Two deals", "One deal"], _s.Names());
    }

    [Fact]
    public void The_same_data_gives_the_same_order_however_it_is_read()
    {
        EveryReason();
        foreach (var name in new[] { "Same", "Same", "same", "Twin" })
        {
            var company = _s.Company(name);
            _s.Task("Same task", due: -1, company: company);
            _s.Task("Same task", due: -1, company: company);
        }

        static string Shape(IReadOnlyList<TodayItem> items) =>
            string.Join("\n", items.Select(i => $"{i.Subject} {string.Join(",", i.Reasons.Select(r => $"{r.Text} {r.TaskId}"))}"));

        Assert.Equal(Shape(_s.Items()), Shape(TodayEngine.Build(TodayScenario.Today, _s.Settings, _s.Reversed())));
    }

    [Fact]
    public void Nothing_ever_mentions_a_priority_score_or_probability()
    {
        EveryReason();
        string[] banned = ["priority", "high", "medium", "low", "score", "probab", "likely", "urgent", "%"];

        Assert.All(_s.Items().SelectMany(i => i.Reasons).SelectMany(r => new[] { r.Text, r.Brief }), text =>
            Assert.DoesNotContain(banned, word => text.Replace("Follow", "", StringComparison.OrdinalIgnoreCase).Contains(word, StringComparison.OrdinalIgnoreCase)));
    }
}

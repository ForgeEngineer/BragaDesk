using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Today;
using static BragaDesk.UnitTests.Today.TodayScenario;

namespace BragaDesk.UnitTests.Today;

/// <summary>Today with two people: Sam looks, Ana is the teammate.</summary>
public sealed class TeamTodayTests
{
    private static readonly Guid Sam = new("00000000-0000-0000-0000-00000000aaaa");
    private static readonly Guid Ana = new("00000000-0000-0000-0000-00000000bbbb");

    private readonly TodayScenario _s = new() { Team = For(Sam) };

    private static TodayTeam For(Guid user, bool everybody = false) => new(user, everybody, [new(Ana, "Ana"), new(Sam, "Sam")]);

    private string[] Mine(Guid user)
    {
        _s.Team = For(user);
        return _s.Names();
    }

    private string[] Everybody()
    {
        _s.Team = For(Sam, everybody: true);
        return _s.Names();
    }

    [Fact]
    public void Mine_is_what_I_am_in_charge_of_and_what_nobody_is()
    {
        foreach (var (name, user) in new[] { ("Anas", (Guid?)Ana), ("Nobodys", null), ("Sams", Sam) })
        {
            var company = _s.Company(name);
            _s.InCharge(company, user);
            _s.Deal(company: company);
        }

        Assert.Equal(["Nobodys", "Sams"], Mine(Sam));
        Assert.Equal(["Anas", "Nobodys"], Mine(Ana));
        Assert.Equal(["Anas", "Nobodys", "Sams"], Everybody());
    }

    [Fact]
    public void A_task_is_on_the_list_of_whose_it_is_whoever_is_in_charge()
    {
        var company = _s.Company("Cobblewick");
        _s.InCharge(company, Sam);
        _s.AssignedTo(_s.Task("Measure the roof", company: company), Ana);

        Assert.Empty(Mine(Sam));
        Assert.Equal(["Cobblewick"], Mine(Ana));
        Assert.Equal("“Measure the roof” is due today", _s.Text());
        Assert.Equal(["Cobblewick"], Everybody());
        Assert.Equal("“Measure the roof” is due today, for Ana", _s.Text());
        Assert.Equal(Ana, _s.Items()[0].Top.UserId);
    }

    [Fact]
    public void A_task_nobody_has_is_on_every_list()
    {
        _s.Task("Renew the license");
        Assert.Single(Mine(Sam));
        Assert.Single(Mine(Ana));
    }

    [Fact]
    public void A_teammates_task_covers_the_follow_up()
    {
        var company = _s.Company();
        _s.InCharge(company, Sam);
        _s.Out(20, company);
        _s.By(Sam);
        Assert.Single(Mine(Sam));

        _s.AssignedTo(_s.Task(due: 5, company: company), Ana);
        Assert.Empty(Mine(Sam));
    }

    [Fact]
    public void A_reply_is_for_whoever_they_replied_to_and_for_the_one_in_charge()
    {
        var company = _s.Company("Cobblewick");
        var odette = _s.Person("Odette Fenwick", company);
        _s.Out(3, person: odette);
        _s.By(Ana);
        _s.In(1, person: odette);
        _s.By(Ana);

        Assert.Empty(Mine(Sam)); // nobody in charge, but the reply is Ana's
        Assert.Equal(["Cobblewick"], Mine(Ana));
        Assert.Equal("Odette Fenwick replied yesterday", _s.Text());
        Assert.Equal(["Cobblewick"], Everybody());
        Assert.Equal("Odette Fenwick replied to Ana yesterday", _s.Text());

        _s.InCharge(company, Sam);
        Assert.Equal(["Cobblewick"], Mine(Sam));
        Assert.Equal("Odette Fenwick replied to Ana yesterday", _s.Text());
    }

    [Fact]
    public void Somebody_unknown_is_never_named_nor_taken_for_me()
    {
        var company = _s.Company();
        _s.In(1, company);
        Assert.Equal(["Acme"], Mine(Sam));
        Assert.Equal("They got in touch yesterday", _s.Text());
    }

    [Fact]
    public void Everybody_lists_the_same_as_one_user_would_see()
    {
        var company = _s.Company("Won it");
        _s.InCharge(company, Ana);
        _s.Deal("Roof", company, stage: DealStage.Won, won: 2);

        Assert.Equal(["Won it"], Everybody());
        Assert.Equal("“Roof” was won 2 days ago. Schedule the first step.", _s.Text());
        _s.Team = null;
        Assert.Equal("You won “Roof” 2 days ago. Schedule the first step.", _s.Text());
    }

    [Fact]
    public void With_one_user_nothing_is_left_out_and_nobody_is_named()
    {
        var company = _s.Company("Cobblewick");
        _s.InCharge(company, Ana);
        _s.AssignedTo(_s.Task(company: company), Ana);
        foreach (var team in new[] { null, new TodayTeam(Sam, false, [new(Sam, "Sam")]) })
        {
            _s.Team = team;
            Assert.Equal(["Cobblewick"], _s.Names());
            Assert.Equal("“Send the quote” is due today", _s.Text());
            Assert.Null(_s.Items()[0].Top.UserId);
        }
    }

    [Fact]
    public void Putting_something_off_is_only_for_me()
    {
        var company = _s.Company();
        _s.Deal(company: company);
        _s.Snooze(TodayReason.DealNeedsAttention, 3, Ago(0), company);
        _s.SnoozedBy(Sam);

        Assert.Empty(Mine(Sam));
        Assert.Single(Mine(Ana));
        Assert.Empty(Everybody());
    }

    [Fact]
    public void New_people_are_only_those_nobody_is_in_charge_of()
    {
        var free = _s.Company("Free");
        _s.InCharge(_s.Company("Anas"), Ana);
        _s.InCharge(_s.Company("Sams"), Sam);
        _s.AssignedTo(_s.Task(due: 9, company: _s.Company("Ana plans to")), Ana);

        Assert.Equal([free], TodayEngine.NewContacts(TodayScenario.Today, _s.Settings, _s.Facts, _s.Items()));
        _s.Team = For(Sam, everybody: true);
        Assert.Equal([free], TodayEngine.NewContacts(TodayScenario.Today, _s.Settings, _s.Facts, []));
        _s.Team = null;
        Assert.Equal(4, TodayEngine.NewContacts(TodayScenario.Today, _s.Settings, _s.Facts, []).Count);
    }

    [Fact]
    public void First_contacts_and_the_week_are_each_persons_own_in_Mine()
    {
        _s.Out(0, _s.Company("A"), hour: 9);
        _s.By(Ana);
        _s.Out(0, _s.Company("B"), hour: 9);
        _s.By(Sam);
        _s.Out(0, _s.Company("C"), hour: 9);
        _s.By(Ana);

        (int, int) Count() => (TodayEngine.FirstContactsOn(TodayScenario.Today, _s.Settings, _s.Facts), TodayEngine.Week(TodayScenario.Today, _s.Settings, _s.Facts).Touches);
        Assert.Equal((1, 1), Count());
        _s.Team = For(Ana);
        Assert.Equal((2, 2), Count());
        _s.Team = For(Ana, everybody: true);
        Assert.Equal((3, 3), Count());
    }

    [Fact]
    public void Whatever_still_belongs_to_somebody_who_left_is_everybodys_and_they_keep_their_name()
    {
        var rosa = Guid.NewGuid();
        var company = _s.Company("Cobblewick");
        _s.InCharge(company, Ana);
        _s.AssignedTo(_s.Task("Measure the roof", company: company), Ana);
        var replied = _s.Company("Larch");
        _s.In(1, replied);
        _s.By(Ana);
        _s.Team = new(rosa, false, [new(Ana, "Ana", IsActive: false), new(rosa, "Rosa"), new(Sam, "Sam")]);

        Assert.Equal(["Cobblewick", "Larch"], _s.Names().Order());
        Assert.Contains(_s.Items(), i => i.Top.Text.Contains("Ana"));

        // Only one is left: no Mine and no Everybody any more, and nothing is hidden.
        _s.Team = new(Sam, false, [new(Ana, "Ana", IsActive: false), new(Sam, "Sam")]);
        Assert.Equal(["Cobblewick", "Larch"], _s.Names().Order());
    }

    [Fact]
    public void The_same_facts_in_another_order_give_the_same_list()
    {
        for (var i = 0; i < 6; i++)
        {
            var company = _s.Company("Same name");
            _s.InCharge(company, i % 2 == 0 ? Sam : null);
            _s.AssignedTo(_s.Task(company: company), i % 3 == 0 ? Ana : Sam);
            _s.In(1, company);
            _s.By(i % 2 == 0 ? Ana : Sam);
        }

        foreach (var everybody in new[] { false, true })
        {
            _s.Team = For(Sam, everybody);
            var other = TodayEngine.Build(TodayScenario.Today, _s.Settings, _s.Reversed() with { Team = _s.Team });
            Assert.Equal(_s.Items().Select(i => (i.Subject, i.Top.Text)), other.Select(i => (i.Subject, i.Top.Text)));
        }
    }
}

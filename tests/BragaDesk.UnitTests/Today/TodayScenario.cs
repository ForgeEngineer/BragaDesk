using System.Globalization;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Today;

namespace BragaDesk.UnitTests.Today;

/// <summary>Facts for the engine, written day by day. Today is Wednesday, December 16, 2026, in New York.</summary>
internal sealed class TodayScenario
{
    public static readonly DateOnly Today = new(2026, 12, 16);

    private readonly List<CompanyFact> _companies = [];
    private readonly List<PersonFact> _people = [];
    private readonly List<DealFact> _deals = [];
    private readonly List<TaskFact> _tasks = [];
    private readonly List<ActivityFact> _activities = [];
    private readonly List<SnoozeFact> _snoozes = [];
    private int _ids;

    public TodaySettings Settings { get; set; } = new("America/New_York", FollowUpCadenceDays: 7, FollowUpMaxAttempts: 3, StaleDealDays: 14);

    /// <summary>Null: an account with one user.</summary>
    public TodayTeam? Team { get; set; }

    public TodayFacts Facts => new(_companies, _people, _deals, _tasks, _activities, _snoozes, Team);

    public IReadOnlyList<TodayItem> Items(DateOnly? today = null) => TodayEngine.Build(today ?? Today, Settings, Facts);

    public string[] Names(DateOnly? today = null) => Items(today).Select(i => i.Name).ToArray();

    /// <summary>The only item's reasons, most important first.</summary>
    public TodayReason[] Reasons(DateOnly? today = null) => Assert.Single(Items(today)).Reasons.Select(r => r.Reason).ToArray();

    /// <summary>The only item's first sentence.</summary>
    public string Text(DateOnly? today = null) => Assert.Single(Items(today)).Top.Text;

    /// <summary>Noon in New York, so many days ago.</summary>
    public static DateTime Ago(int days, int hour = 12) =>
        new DateTime(2026, 12, 16, hour + 5, 0, 0, DateTimeKind.Utc).AddDays(-days);

    public static DateTime Utc(string instant) =>
        DateTime.Parse(instant, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);

    public Guid Company(string name = "Acme", RelationshipStatus status = RelationshipStatus.Lead, bool doNotContact = false, int? emailFailed = null)
    {
        var id = NextId();
        _companies.Add(new CompanyFact(id, name, status, doNotContact, emailFailed is { } days ? Ago(days) : null));
        return id;
    }

    public Guid Person(string name = "Mike Jones", Guid? company = null, RelationshipStatus status = RelationshipStatus.Lead, bool doNotContact = false, int? emailFailed = null)
    {
        var id = NextId();
        _people.Add(new PersonFact(id, name, company, status, doNotContact, emailFailed is { } days ? Ago(days) : null));
        return id;
    }

    public Guid Deal(
        string title = "Roof", Guid? company = null, Guid? person = null, DealStage stage = DealStage.ProposalSent, decimal? value = null,
        DateOnly? expires = null, int changed = 0, int? won = null, bool firstStepDone = false)
    {
        var id = NextId();
        _deals.Add(new DealFact(id, title, company, person, stage, value, expires, Ago(changed), won is { } days ? Ago(days) : null, firstStepDone));
        return id;
    }

    public Guid Task(string title = "Send the quote", int? due = 0, Guid? company = null, Guid? person = null, Guid? deal = null, bool followUp = false, DateTime? created = null)
    {
        var id = NextId();
        _tasks.Add(new TaskFact(id, title, due is { } days ? Today.AddDays(days) : null, created ?? Ago(30), company, person, deal, followUp));
        return id;
    }

    public TodayScenario Out(int daysAgo, Guid? company = null, Guid? person = null, Guid? deal = null, int hour = 12) =>
        Log(ActivityDirection.Outbound, Ago(daysAgo, hour), company, person, deal);

    public TodayScenario In(int daysAgo, Guid? company = null, Guid? person = null, Guid? deal = null, int hour = 12, DateTime? recorded = null) =>
        Log(ActivityDirection.Inbound, Ago(daysAgo, hour), company, person, deal, recorded: recorded);

    public TodayScenario Log(
        ActivityDirection direction, DateTime at, Guid? company = null, Guid? person = null, Guid? deal = null, bool imported = false, DateTime? recorded = null, bool noContact = false)
    {
        var type = direction == ActivityDirection.Internal ? ActivityType.Note : ActivityType.Email;
        _activities.Add(new ActivityFact(type, direction, at, recorded ?? at, company, person, deal, imported, noContact, NextId()));
        return this;
    }

    public void Snooze(TodayReason reason, int until, DateTime at, Guid? company = null, Guid? person = null) =>
        _snoozes.Add(new SnoozeFact(company, person, reason, Today.AddDays(until), at));

    /// <summary>The message logged last.</summary>
    public Guid LastMessage => _activities[^1].Id!.Value;

    /// <summary>What the only item offers "No reply needed" for: the last message the user is shown.</summary>
    public Guid Shown => Assert.Single(Items()).Reasons.Single(r => r.Reason == TodayReason.Replied).LastMessageId!.Value;

    /// <summary>"No reply needed", as the command does it. How many messages it covered.</summary>
    public int NoReplyNeeded(Guid shown, DateTime at, Guid? company = null, Guid? person = null)
    {
        var covered = TodayEngine.MessagesUpTo(Today, Settings, Facts, Subject(company, person), shown)!;
        Mark(covered, at);
        return covered.Count;
    }

    public void Undo(DateTime at, Guid? company = null, Guid? person = null) =>
        Mark(TodayEngine.MessagesMarkedAt(Today, Settings, Facts, Subject(company, person), at), null);

    public TodayWeek Week() => TodayEngine.Week(Today, Settings, Facts);

    public bool Waits(Guid message) => TodayEngine.WaitsFor(Today, Settings, Facts, message) is not null;

    private void Mark(IReadOnlyList<Guid> ids, DateTime? at)
    {
        for (var i = 0; i < _activities.Count; i++)
        {
            _activities[i] = ids.Contains(_activities[i].Id!.Value) ? _activities[i] with { NoReplyNeededUtc = at } : _activities[i];
        }
    }

    private static TodaySubject Subject(Guid? company, Guid? person) =>
        company is { } c ? new(TodaySubjectKind.Company, c) : new(TodaySubjectKind.Person, person!.Value);

    /// <summary>The same facts read in the opposite order.</summary>
    public TodayFacts Reversed() => new(
        [.. _companies.AsEnumerable().Reverse()], [.. _people.AsEnumerable().Reverse()], [.. _deals.AsEnumerable().Reverse()],
        [.. _tasks.AsEnumerable().Reverse()], [.. _activities.AsEnumerable().Reverse()], [.. _snoozes.AsEnumerable().Reverse()]);

    // ---- For teams ----

    public void InCharge(Guid company, Guid? user) => Change(_companies, c => c.Id == company, c => c with { InChargeUserId = user });

    public void PersonInCharge(Guid person, Guid? user) => Change(_people, p => p.Id == person, p => p with { InChargeUserId = user });

    public void AssignedTo(Guid task, Guid? user) => Change(_tasks, t => t.Id == task, t => t with { AssignedToUserId = user });

    /// <summary>The activity logged last.</summary>
    public void By(Guid? user) => _activities[^1] = _activities[^1] with { ByUserId = user };

    /// <summary>The snooze made last.</summary>
    public void SnoozedBy(Guid? user) => _snoozes[^1] = _snoozes[^1] with { UserId = user };

    private static void Change<T>(List<T> all, Predicate<T> which, Func<T, T> change)
    {
        var at = all.FindIndex(which);
        all[at] = change(all[at]);
    }

    private Guid NextId() => new(++_ids, 0, 0, new byte[8]);
}

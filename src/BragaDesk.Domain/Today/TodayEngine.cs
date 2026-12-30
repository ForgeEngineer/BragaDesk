using BragaDesk.Domain.Common;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Domain.Today;

/// <summary>
/// Decides what needs the user today, and in which order (CLAUDE.md §1.6). Plain rules over facts that were already read:
/// no database, no clock, no AI. The same facts always give the same list.
/// </summary>
public static class TodayEngine
{
    /// <summary>How long a won deal asks for its first step; as long as it stays on the pipeline board.</summary>
    public const int WonWithinDays = 30;

    public static IReadOnlyList<TodayItem> Build(DateOnly today, TodaySettings settings, TodayFacts facts) =>
        new Run(today, settings, facts).Items();

    /// <summary>
    /// How many companies we contacted for the very first time today. One that contacted us first is not a first contact
    /// of ours.
    /// </summary>
    public static int FirstContactsOn(DateOnly today, TodaySettings settings, TodayFacts facts) =>
        new Run(today, settings, facts).FirstContacts();

    /// <summary>
    /// Leads nobody contacted yet, who may be suggested today: not Do Not Contact, not already on the list
    /// (<paramref name="items"/>), not put off. In no particular order.
    /// </summary>
    public static IReadOnlyList<Guid> NewContacts(DateOnly today, TodaySettings settings, TodayFacts facts, IReadOnlyList<TodayItem> items) =>
        new Run(today, settings, facts).NewContacts(items);

    /// <summary>
    /// The same new contacts, the nearest first. Equally near ones, and at the end those without a distance, stay in the order
    /// they came in.
    /// </summary>
    public static IReadOnlyList<Guid> NearestFirst(IReadOnlyList<Guid> companyIds, TodayFacts facts)
    {
        var miles = facts.Companies.ToDictionary(c => c.Id, c => c.DistanceMiles);
        return companyIds.OrderBy(id => miles.GetValueOrDefault(id) ?? double.MaxValue).ToList();
    }

    /// <summary>The weekly line: in "Mine", what the user did, and the deals they or nobody is in charge of.</summary>
    public static TodayWeek Week(DateOnly today, TodaySettings settings, TodayFacts facts) =>
        new Run(today, settings, facts).Week();

    /// <summary>
    /// "No reply needed" (CLAUDE.md §1.34): the messages of this company or person that it covers. All that still wait, up to
    /// <paramref name="shownId"/>, the last one the user was shown; one written down after it was not seen, and keeps waiting. Null
    /// when that message is not theirs.
    /// </summary>
    public static IReadOnlyList<Guid>? MessagesUpTo(DateOnly today, TodaySettings settings, TodayFacts facts, TodaySubject subject, Guid shownId) =>
        new Run(today, settings, facts).MessagesUpTo(subject, shownId);

    /// <summary>"Undo": the messages of this company or person that were marked at that very moment.</summary>
    public static IReadOnlyList<Guid> MessagesMarkedAt(DateOnly today, TodaySettings settings, TodayFacts facts, TodaySubject subject, DateTime utc) =>
        new Run(today, settings, facts).MessagesMarkedAt(subject, utc);

    /// <summary>On whose item this message still waits for an answer, snoozed or not; null when it doesn't.</summary>
    public static TodaySubject? WaitsFor(DateOnly today, TodaySettings settings, TodayFacts facts, Guid messageId) =>
        new Run(today, settings, facts).WaitsFor(messageId);

    private sealed class Run
    {
        private readonly DateOnly _today;
        private readonly TodaySettings _settings;
        private readonly TodayFacts _facts;
        private readonly Dictionary<Guid, CompanyFact> _companies;
        private readonly Dictionary<Guid, PersonFact> _people;
        private readonly Dictionary<Guid, DealFact> _deals;
        private readonly HashSet<TodaySubject> _failing;
        private readonly ILookup<TodaySubject, ActivityFact> _activities;
        private readonly ILookup<TodaySubject, DealFact> _dealsOf;
        private readonly ILookup<TodaySubject, TaskFact> _tasksOf;

        // Null with one user: then nothing below asks who did what.
        private readonly TodayTeam? _team;
        private readonly HashSet<Guid> _active;
        private readonly bool _mine;

        public Run(DateOnly today, TodaySettings settings, TodayFacts facts)
        {
            (_today, _settings, _facts) = (today, settings, facts);
            _active = facts.Team?.Users.Where(u => u.IsActive).Select(u => u.Id).ToHashSet() ?? [];
            _team = _active.Count > 1 ? facts.Team : null;
            _mine = _team is { ShowsEverybody: false };
            _companies = facts.Companies.ToDictionary(c => c.Id);
            _people = facts.People.ToDictionary(p => p.Id);
            _deals = facts.Deals.ToDictionary(d => d.Id);
            _activities = facts.Activities.SelectMany(a => SubjectsOf(a).Select(s => (s, a))).ToLookup(x => x.s, x => x.a);
            _failing = [.. facts.Companies.Where(c => c.EmailFailedUtc is not null).Select(c => Company(c.Id)),
                .. facts.People.Where(p => p.EmailFailedUtc is not null).Select(p => SubjectOf(null, p.Id)!.Value)];
            _dealsOf = facts.Deals.ToLookup(d => SubjectOf(d.CompanyId, d.PersonId) ?? default);
            _tasksOf = facts.OpenTasks.ToLookup(t => SubjectOf(t.CompanyId, t.PersonId, t.DealId) ?? new(TodaySubjectKind.Task, t.Id));
        }

        public IReadOnlyList<TodayItem> Items()
        {
            var snoozes = _facts.Snoozes
                .Where(IsOffMyList)
                .ToLookup(s => s.CompanyId is { } company ? Company(company) : Person(s.PersonId!.Value));

            return _activities.Select(g => g.Key).Concat(_dealsOf.Select(g => g.Key)).Concat(_tasksOf.Select(g => g.Key))
                .Concat(_failing)
                .Where(s => s != default)
                .Distinct()
                .Select(ItemFor)
                .OfType<Ranked>()
                .Where(r => !snoozes[r.Item.Subject].Any(s => StaysSnoozed(r.Item.Top, s)))
                .OrderBy(r => r.Item.Top.Reason.Rank())
                .ThenByDescending(r => r.Value)
                .ThenBy(r => r.Item.Top.Since)
                .ThenBy(r => r.Item.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Item.Name, StringComparer.Ordinal)
                .ThenBy(r => r.Item.Subject.Id)
                .Select(r => r.Item)
                .ToList();
        }

        public int FirstContacts() =>
            _activities.Count(g => g.Key.Kind == TodaySubjectKind.Company
                && g.Where(IsContact).OrderBy(a => a.OccurredUtc).ThenByDescending(a => a.Direction).FirstOrDefault() is { Direction: ActivityDirection.Outbound } first
                && LocalDay(first.OccurredUtc) == _today
                && (!_mine || IsMeOrUnknown(first.ByUserId)));

        public TodayWeek Week() => TodayWeek.From(
            _today, _settings.TimeZoneId,
            _mine ? _facts.Activities.Where(a => a.ByUserId == _team!.UserId).ToList() : _facts.Activities,
            _mine ? _facts.Deals.Where(d => SubjectOf(d.CompanyId, d.PersonId) is not { } subject || IsMeOrUnknown(InChargeOf(subject))).ToList() : _facts.Deals);

        public IReadOnlyList<Guid> NewContacts(IReadOnlyList<TodayItem> items)
        {
            var taken = items.Select(i => i.Subject.Id)
                .Concat(_facts.Snoozes.Where(IsOffMyList).Select(s => s.CompanyId).OfType<Guid>())
                .ToHashSet();
            return _facts.Companies
                .Where(c => c is { Status: RelationshipStatus.Lead, DoNotContact: false } && !taken.Contains(c.Id) && !_activities[Company(c.Id)].Any(IsContact))
                .Where(c => _team is null || (IsNobody(c.InChargeUserId) && !_tasksOf[Company(c.Id)].Any(t => !IsMeOrUnknown(t.AssignedToUserId))))
                .Select(c => c.Id)
                .ToList();
        }

        public IReadOnlyList<Guid>? MessagesUpTo(TodaySubject subject, Guid shownId)
        {
            if (_activities[subject].FirstOrDefault(a => a.Id == shownId) is not { } shown)
            {
                return null;
            }

            return Waiting(ContactsOf(subject)).Where(m => ByRecorded.Compare(m, shown) <= 0).Select(m => m.Id).OfType<Guid>().ToList();
        }

        public IReadOnlyList<Guid> MessagesMarkedAt(TodaySubject subject, DateTime utc) =>
            _activities[subject].Where(a => a.NoReplyNeededUtc == utc).Select(a => a.Id).OfType<Guid>().ToList();

        public TodaySubject? WaitsFor(Guid messageId)
        {
            foreach (var subject in _facts.Activities.Where(a => a.Id == messageId).SelectMany(SubjectsOf))
            {
                var (_, status, doNotContact) = Describe(subject);
                if (!doNotContact && status != RelationshipStatus.NotInterested
                    && ForContact(subject, _tasksOf[subject].Where(t => !t.IsFollowUp || !IsDoNotContact(t.PersonId)).ToList()) is { Reason: TodayReason.Replied }
                    && Waiting(ContactsOf(subject)).Any(m => m.Id == messageId))
                {
                    return subject;
                }
            }

            return null;
        }

        private bool IsOffMyList(SnoozeFact snooze) => snooze.UntilOn > _today && (_team is null || IsMeOrUnknown(snooze.UserId));

        // Whoever left the team can't be waited for: what is still theirs is everybody's.
        private bool IsNobody(Guid? userId) => userId is not { } id || !_active.Contains(id);

        private bool IsMeOrUnknown(Guid? userId) => IsNobody(userId) || userId == _team?.UserId;

        private Guid? InChargeOf(TodaySubject subject) => subject.Kind switch
        {
            TodaySubjectKind.Company => _companies[subject.Id].InChargeUserId,
            TodaySubjectKind.Person => _people[subject.Id].InChargeUserId,
            _ => null,
        };

        // A teammate, by name; null for the user themselves, when it is not known, and with one user.
        private string? Teammate(Guid? userId) =>
            _team is not null && userId is { } id && id != _team.UserId ? _team.Users.FirstOrDefault(u => u.Id == id)?.Name : null;

        // Something more important than what was snoozed brings it back; so does another reply after a snoozed reply.
        private static bool StaysSnoozed(TodayReasonLine top, SnoozeFact snooze) =>
            top.Reason.Rank() >= snooze.Reason.Rank()
            && !(top.Reason == TodayReason.Replied && top.ReplyRecordedUtc > snooze.SnoozedUtc);

        private Ranked? ItemFor(TodaySubject subject)
        {
            var (name, status, doNotContact) = Describe(subject);
            var quiet = doNotContact || status == RelationshipStatus.NotInterested;

            // A reminder to follow up with someone who may not be contacted is as good as gone; tasks the user wrote stay.
            var tasks = _tasksOf[subject].Where(t => !t.IsFollowUp || !(quiet || IsDoNotContact(t.PersonId))).ToList();
            var reasons = tasks.Where(t => !_mine || IsMeOrUnknown(t.AssignedToUserId)).Select(ForTask).OfType<TodayReasonLine>().ToList();
            var deals = quiet ? [] : _dealsOf[subject].Where(d => !IsDoNotContact(d.PersonId)).ToList();

            if (!quiet && subject.Kind != TodaySubjectKind.Task)
            {
                // Whether something was planned looks at everybody's tasks, also in "Mine".
                var isMine = !_mine || IsMeOrUnknown(InChargeOf(subject));
                if (isMine)
                {
                    reasons.AddRange(deals.SelectMany(d => ForDeal(d, subject, tasks)));
                    reasons.AddRange(ForAddresses(subject, tasks));
                }

                if (ForContact(subject, tasks) is { } contact && (contact.Reason == TodayReason.Replied ? IsMyReply(contact, subject) : isMine))
                {
                    reasons.Add(contact);
                }
            }

            if (reasons.Count == 0)
            {
                return null;
            }

            reasons = reasons
                .OrderBy(r => r.Reason.Rank())
                .ThenByDescending(r => r.Value ?? 0)
                .ThenBy(r => r.Since)
                .ThenBy(r => r.Text, StringComparer.Ordinal)
                .ThenBy(r => r.TaskId ?? r.DealId)
                .ToList();

            var open = deals.Where(d => d.IsOpen && d.Value is not null).Select(d => d.Value!.Value).ToList();
            var won = reasons.Where(r => r.Reason == TodayReason.DealWon).Sum(r => r.Value ?? 0);
            return new Ranked(
                new TodayItem(subject, name, reasons, open.Count > 0 ? open.Sum() : null, doNotContact),
                open.Sum() + won);
        }

        // A reply is for whoever they replied to; for the teammate in charge as well, who would otherwise not know of it.
        private bool IsMyReply(TodayReasonLine reply, TodaySubject subject) =>
            !_mine || reply.UserId == _team!.UserId || (IsNobody(reply.UserId) ? IsMeOrUnknown(InChargeOf(subject)) : InChargeOf(subject) == _team.UserId);

        private TodayReasonLine? ForTask(TaskFact task)
        {
            if (task.DueOn is not { } due || due > _today)
            {
                return null;
            }

            var late = DaysSince(due);
            var text = late == 0 ? $"{TodayText.Quoted(task.Title)} is due today" : $"{TodayText.Quoted(task.Title)} was due {TodayText.Ago(late)}";
            if (Teammate(task.AssignedToUserId) is { } whose)
            {
                text += $", for {whose}";
            }

            var deal = task.DealId is { } id ? _deals.GetValueOrDefault(id) : null;
            return new TodayReasonLine(
                late == 0 ? TodayReason.TaskDueToday : TodayReason.TaskOverdue, text, text, due,
                PersonId: Known(task.PersonId), DealId: deal?.Id, DealTitle: deal?.Title, Value: deal?.Value,
                TaskId: task.Id, TaskDueOn: due, IsFollowUp: task.IsFollowUp, UserId: _team is null ? null : task.AssignedToUserId);
        }

        private IEnumerable<TodayReasonLine> ForDeal(DealFact deal, TodaySubject subject, List<TaskFact> openTasks)
        {
            var title = TodayText.Quoted(deal.Title);
            var hasStep = openTasks.Any(t => t.DealId == deal.Id);
            TodayReasonLine Line(TodayReason reason, string text, string brief, DateOnly since) =>
                new(reason, text, brief, since, PersonId: Known(deal.PersonId), DealId: deal.Id, DealTitle: deal.Title, Value: deal.Value);

            if (deal is { Stage: DealStage.Won, WonUtc: { } wonUtc })
            {
                var wonOn = LocalDay(wonUtc);
                var planned = openTasks.Any(t => t.CreatedUtc >= wonUtc); // on the company counts too
                if (!hasStep && !planned && !deal.FirstStepDone && DaysSince(wonOn) <= WonWithinDays)
                {
                    var ago = TodayText.Ago(DaysSince(wonOn));
                    yield return Line(TodayReason.DealWon, $"{(_team is null ? $"You won {title}" : $"{title} was won")} {ago}. Schedule the first step.", $"schedule the first step of {title}", wonOn);
                }

                yield break;
            }

            if (!deal.IsOpen)
            {
                yield break;
            }

            if (deal.ExpiresOn is { } expires && expires <= _today)
            {
                var when = expires == _today ? "expires today" : $"expired {TodayText.Ago(DaysSince(expires))}";
                yield return Line(TodayReason.QuoteExpired, $"The quote for {title} {when}", $"the quote {when}", expires);
            }

            // What was logged on the deal, or on whom it is with, unless it was about another deal.
            var last = _activities[subject]
                .Where(a => !a.IsImported && !a.IsNoContact && (a.DealId == deal.Id || a.DealId is null))
                .Select(a => a.OccurredUtc)
                .Append(deal.ChangedUtc)
                .Max();
            var lastOn = LocalDay(last);
            var quietDays = DaysSince(lastOn);
            var stale = quietDays >= _settings.StaleDealDays;
            if (!hasStep || stale)
            {
                var text = !hasStep && stale ? $"{title} has no next step, and nothing new for {TodayText.Days(quietDays)}"
                    : !hasStep ? $"{title} has no next step"
                    : $"Nothing new on {title} for {TodayText.Days(quietDays)}";
                yield return Line(TodayReason.DealNeedsAttention, text, text.StartsWith("Nothing", StringComparison.Ordinal) ? "n" + text[1..] : text, lastOn);
            }
        }

        // Until the address is changed, or the user got through to them in another way or planned to. A reminder made with
        // the email itself is no such plan: it is saved after the email left, sometimes later than the failure came back.
        private IEnumerable<TodayReasonLine> ForAddresses(TodaySubject subject, List<TaskFact> openTasks)
        {
            if (!_failing.Contains(subject))
            {
                yield break;
            }

            var company = subject.Kind == TodaySubjectKind.Company ? _companies[subject.Id] : null;
            var failed = _facts.People
                .Where(p => p.EmailFailedUtc is not null && !p.DoNotContact && (company is null ? p.Id == subject.Id : p.CompanyId == company.Id))
                .Select(p => (Id: (Guid?)p.Id, p.Name, Utc: p.EmailFailedUtc!.Value))
                .ToList();
            if (company?.EmailFailedUtc is { } companyFailed)
            {
                failed.Add((null, company.Name, companyFailed));
            }

            foreach (var (id, name, utc) in failed)
            {
                if (!_activities[subject].Any(a => IsContact(a) && a.OccurredUtc > utc) && !openTasks.Any(t => !t.IsFollowUp && t.CreatedUtc > utc))
                {
                    var email = _team is null ? "your email" : "an email";
                    yield return new TodayReasonLine(
                        TodayReason.AddressFails, $"This address doesn't work: {email} to {name} came back", $"{email} came back, the address doesn't work",
                        LocalDay(utc), PersonId: id);
                }
            }
        }

        // The order messages were written down in. Several found by one look in the mailbox have the same moment.
        private static readonly Comparer<ActivityFact> ByRecorded = Comparer<ActivityFact>.Create((a, b) =>
            (a.RecordedUtc, a.OccurredUtc, a.Id ?? default).CompareTo((b.RecordedUtc, b.OccurredUtc, b.Id ?? default)));

        // Oldest first. A reply at the same instant as our last message counts as an answer to it.
        private List<ActivityFact> ContactsOf(TodaySubject subject) => _activities[subject]
            .Where(a => IsContact(a) && !IsDoNotContact(a.PersonId))
            .OrderBy(a => a.OccurredUtc).ThenBy(a => a.Direction).ThenBy(a => a.RecordedUtc)
            .ToList();

        // What they said since our last contact, without what needs no reply.
        private static List<ActivityFact> Waiting(List<ActivityFact> contacts) => contacts
            .Skip(contacts.FindLastIndex(c => c.Direction == ActivityDirection.Outbound) + 1)
            .Where(c => c.NoReplyNeededUtc is null)
            .ToList();

        private TodayReasonLine? ForContact(TodaySubject subject, List<TaskFact> openTasks)
        {
            var contacts = ContactsOf(subject);
            if (contacts.Count == 0)
            {
                return null;
            }

            var latest = contacts[^1];
            var waiting = Waiting(contacts);
            if (latest.Direction == ActivityDirection.Inbound)
            {
                if (waiting.Count == 0)
                {
                    return null; // no reply needed; and they did reply, so nobody waits for one from them either
                }

                latest = waiting[^1];
            }

            var on = LocalDay(latest.OccurredUtc);
            var days = DaysSince(on);
            var person = Known(latest.PersonId);

            if (latest.Direction == ActivityDirection.Inbound)
            {
                if (openTasks.Any(t => t.CreatedUtc >= latest.RecordedUtc))
                {
                    return null; // the next step was planned after hearing from them
                }

                var who = person is { } id ? _people[id].Name : "They";
                var answered = contacts.Any(c => c.Direction == ActivityDirection.Outbound);
                var verb = Teammate(latest.ByUserId) is { } reached ? (answered ? $"replied to {reached}" : $"contacted {reached}")
                    : answered ? "replied"
                    : _team is not null && latest.ByUserId is null ? "got in touch"
                    : "contacted you";
                return new TodayReasonLine(
                    TodayReason.Replied, $"{who} {verb} {TodayText.Ago(days)}", $"they {verb} {TodayText.Ago(days)}", on,
                    PersonId: person, RepliedBy: latest.Type, ReplyRecordedUtc: latest.RecordedUtc, ActivityId: latest.Id,
                    UserId: _team is null ? null : latest.ByUserId, LastMessageId: waiting.Max(ByRecorded)!.Id);
            }

            if (days < _settings.FollowUpCadenceDays || openTasks.Count > 0)
            {
                return null;
            }

            var tries = contacts.Count - 1 - contacts.FindLastIndex(c => c.Direction == ActivityDirection.Inbound);
            var triesText = TodayText.Count(tries, "try", "tries");
            return tries < _settings.FollowUpMaxAttempts
                ? new TodayReasonLine(TodayReason.FollowUpDue, $"No reply in {TodayText.Days(days)}, {triesText} so far", $"no reply in {TodayText.Days(days)}", on, PersonId: person)
                : new TodayReasonLine(TodayReason.NoReplyAfterAllAttempts, $"No reply in {TodayText.Days(days)} after {triesText}. Try later or let it go?", $"no reply after {triesText}", on, PersonId: person);
        }

        private (string Name, RelationshipStatus Status, bool DoNotContact) Describe(TodaySubject subject)
        {
            switch (subject.Kind)
            {
                case TodaySubjectKind.Company:
                    var company = _companies[subject.Id];
                    return (company.Name, company.Status, company.DoNotContact);
                case TodaySubjectKind.Person:
                    var person = _people[subject.Id];
                    return (person.Name, person.Status, person.DoNotContact);
                default:
                    return (_tasksOf[subject].Single().Title, RelationshipStatus.Lead, false);
            }
        }

        // The company if there is one, else the person's company, else the person, else whoever the deal is with.
        private TodaySubject? SubjectOf(Guid? companyId, Guid? personId, Guid? dealId = null)
        {
            if (companyId is { } c && _companies.ContainsKey(c))
            {
                return Company(c);
            }

            if (personId is { } p && _people.TryGetValue(p, out var person))
            {
                return person.CompanyId is { } own && _companies.ContainsKey(own) ? Company(own) : Person(p);
            }

            return dealId is { } d && _deals.TryGetValue(d, out var deal) ? SubjectOf(deal.CompanyId, deal.PersonId) : null;
        }

        // An activity can belong to several, as in the timeline: its company, its person's company, and its deal's.
        private IEnumerable<TodaySubject> SubjectsOf(ActivityFact a) =>
            new[] { SubjectOf(a.CompanyId, null), SubjectOf(null, a.PersonId), SubjectOf(null, null, a.DealId) }.OfType<TodaySubject>().Distinct();

        private static bool IsContact(ActivityFact a) => ContactRules.IsContact(a.Direction, a.IsImported, a.IsNoContact);

        private bool IsDoNotContact(Guid? personId) => personId is { } id && _people.GetValueOrDefault(id)?.DoNotContact == true;

        private Guid? Known(Guid? personId) => personId is { } id && _people.ContainsKey(id) ? id : null;

        private DateOnly LocalDay(DateTime utc) => AccountCalendar.Today(utc, _settings.TimeZoneId);

        private int DaysSince(DateOnly day) => _today.DayNumber - day.DayNumber;

        private static TodaySubject Company(Guid id) => new(TodaySubjectKind.Company, id);

        private static TodaySubject Person(Guid id) => new(TodaySubjectKind.Person, id);

        private sealed record Ranked(TodayItem Item, decimal Value);
    }
}

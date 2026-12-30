using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Messages;
using BragaDesk.Infrastructure.Identity;
using BragaDesk.Infrastructure.Persistence;

namespace BragaDesk.Infrastructure.Demo;

/// <summary>What is in <c>SeedData/demo-story.json</c>. Days are counted from today: <c>ago</c> back, <c>dueIn</c> forward.</summary>
public sealed record DemoStoryFile(
    DemoBusiness Account, DemoUser User, IReadOnlyList<DemoUser> Team, IReadOnlyList<DemoCompany> Companies, IReadOnlyList<DemoTask> Tasks,
    IReadOnlyList<DemoPlace> Places)
{
    private static readonly Lazy<DemoStoryFile> File = new(() => DemoFiles.Read<DemoStoryFile>("demo-story.json"));

    public static DemoStoryFile Story => File.Value;
}

/// <summary>An invented town. It isn't on any map, so the story says where it is.</summary>
public sealed record DemoPlace(string Name, double Latitude, double Longitude);

/// <param name="StartsFrom">"Where you start from".</param>
public sealed record DemoBusiness(string Name, string PostalAddress, string WhatWeDo, string AboutMyWork, string Website, string StartsFrom);

public sealed record DemoUser(string? Key, string Name, string Email);

public sealed record DemoCompany(
    string Name, string Industry, string City, string Phone, string Email, string Source, IReadOnlyList<string> Tags, string? Status, string? InCharge,
    bool DoNotContact, string? Observation, IReadOnlyList<DemoPerson> People, IReadOnlyList<DemoDeal>? Deals, IReadOnlyList<DemoEntry>? Log, IReadOnlyList<DemoTask>? Tasks);

public sealed record DemoPerson(string Name, string? Title, string? Phone, string? Email);

public sealed record DemoDeal(string Title, string Stage, decimal? Value, int Created, int? Changed, int? Closed, int? ExpiresIn, int? CloseIn, string? Reason);

/// <param name="What">"call out", "meeting in", "email out", "note", or "reply": an answer to the email before it.</param>
public sealed record DemoEntry(int Ago, string At, string By, string What, string? With, string? Subject, string Text);

public sealed record DemoTask(string Title, int DueIn, int Created, int? Done, string By, string For, string? With, string? Deal);

/// <summary>
/// Writes the invented customers into a new account, with every day counted from today in the account's time zone, so that it
/// always looks as if it had been used until this morning.
/// </summary>
public sealed class DemoStory(AppDbContext db, IStarterTemplates templates, DateTime utcNow, Account account, IReadOnlyDictionary<string, AppUser> users)
{
    public const string State = "NC";
    private const int LeadsCameDaysAgo = 12;

    /// <summary>The first and the last thing that happened today.</summary>
    private static readonly Lazy<(TimeSpan First, TimeSpan Last)> Morning = new(() =>
    {
        var times = DemoStoryFile.Story.Companies.SelectMany(c => c.Log ?? []).Where(l => l.Ago == 0).Select(l => TimeOfDay(l.At)).ToList();
        return (times.Min(), times.Max());
    });

    private readonly DateOnly _today = AccountCalendar.Today(utcNow, account.TimeZoneId);
    private readonly Dictionary<string, Mailbox> _mailboxes = users.ToDictionary(u => u.Key, u => DemoUserSetup.MailboxOf(u.Value));

    /// <summary>Only adds: the caller saves.</summary>
    public void Write()
    {
        db.Mailboxes.AddRange(_mailboxes.Values);
        foreach (var starter in templates.All)
        {
            var template = MessageTemplate.Create(account.Id, starter.Name, starter.Channel, starter.Subject, starter.Body);
            template.MarkChecked(utcNow);
            db.MessageTemplates.Add(template);
        }

        foreach (var company in DemoStoryFile.Story.Companies)
        {
            Write(company);
        }

        foreach (var task in DemoStoryFile.Story.Tasks)
        {
            Write(task, null, [], []);
        }
    }

    public static void Describe(Account account)
    {
        var business = DemoStoryFile.Story.Account;
        account.SetPostalAddress(business.PostalAddress);
        account.SetWhatWeDo(business.WhatWeDo);
        account.SetAboutMyWork(business.AboutMyWork);
        account.SetWebsite(business.Website);
        account.SetStartingPlace(business.StartsFrom);
    }

    private void Write(DemoCompany from)
    {
        var log = from.Log ?? [];
        var first = Moment(log.Count == 0 ? LeadsCameDaysAgo : log.Max(l => l.Ago), "09:00");
        var source = Enum.Parse<Source>(from.Source);

        var company = Company.Create(account.Id, from.Name, from.Status is null ? RelationshipStatus.Lead : Enum.Parse<RelationshipStatus>(from.Status), source);
        company.UpdateDetails(from.Email[(from.Email.IndexOf('@') + 1)..], from.Phone, from.Email, from.Industry, from.City, State, source);
        company.SetTags(from.Tags);
        company.SetDoNotContact(from.DoNotContact);
        company.WriteObservation(from.Observation, first);
        company.PutInCharge(from.InCharge is null ? null : users[from.InCharge].Id);
        Add(company, first, first);

        var people = new Dictionary<string, Person>();
        foreach (var who in from.People)
        {
            var person = Person.Create(account.Id, who.Name, company.Id, company.Status, source);
            person.UpdateDetails(who.Name, who.Title, who.Email, who.Phone, null, source);
            if (people.Count == 0)
            {
                person.MakePrimaryContact();
            }

            Add(person, first, first);
            people.Add(who.Name, person);
        }

        var deals = (from.Deals ?? []).ToDictionary(d => d.Title, d => Write(d, company, people.Values.FirstOrDefault()));
        SentEmail? sent = null;
        foreach (var entry in log)
        {
            sent = Write(entry, company, entry.With is null ? null : people[entry.With], sent);
        }

        foreach (var task in from.Tasks ?? [])
        {
            Write(task, company, people, deals);
        }
    }

    private Deal Write(DemoDeal from, Company company, Person? person)
    {
        var stage = Enum.Parse<DealStage>(from.Stage);
        var isOpen = stage is not (DealStage.Won or DealStage.Lost);
        var deal = Deal.Create(
            account.Id, from.Title, company.Id, person?.Id, isOpen ? stage : DealStage.ProposalSent, from.Value,
            from.ExpiresIn is { } expires ? _today.AddDays(expires) : null, from.CloseIn is { } close ? _today.AddDays(close) : null);
        var changed = Moment(from.Closed ?? from.Changed ?? from.Created, "15:00");
        if (stage == DealStage.Won)
        {
            deal.MarkWon(changed);
        }
        else if (stage == DealStage.Lost)
        {
            deal.MarkLost(changed, from.Reason);
        }

        Add(deal, Moment(from.Created, "09:30"), changed);
        return deal;
    }

    /// <summary>What was sent, when this entry is an email with its text, so the next one can answer it.</summary>
    private SentEmail? Write(DemoEntry from, Company company, Person? person, SentEmail? sent)
    {
        var at = Moment(from.Ago, from.At);
        var by = users[from.By];
        var text = from.Text.Replace("{me}", by.Name, StringComparison.Ordinal);
        if (from.What == "reply")
        {
            var reply = ReceivedEmail.Create(
                account.Id, by.Id, $"{Guid.CreateVersion7():N}@{company.Website}", MailKind.Reply, at, person!.Name, person.Email, from.Subject!,
                sent!.MessageId, new MailText(text, sent.Text, [], false));
            reply.BelongsTo(company.Id, person.Id);
            reply.Answers(sent.Id);
            Add(reply, at, at);
            Add(reply.Log(), at, at);
            return null;
        }

        if (from.What == "email out" && from.Subject is not null)
        {
            var email = SentEmail.Create(
                _mailboxes[from.By], Guid.NewGuid(), EmailKind.Message, person!.Name, person.Email!, from.Subject, text,
                EmailFooter.Build(account.PostalAddress, account.OptOutSentence), company.Id, person.Id, null, at);
            email.Accept(at);
            var (activity, _) = email.Record(person.Name, mayFollowUp: false);
            Add(email, at, at);
            Add(activity!, at, at);
            return email;
        }

        var words = from.What.Split(' ');
        var type = words[0] == "linkedin" ? ActivityType.LinkedInMessage : Enum.Parse<ActivityType>(words[0], ignoreCase: true);
        var direction = type == ActivityType.Note ? ActivityDirection.Internal : words[1] == "in" ? ActivityDirection.Inbound : ActivityDirection.Outbound;
        Add(Activity.Create(account.Id, type, direction, at, text, company.Id, person?.Id, byUserId: by.Id), at, at);
        return sent;
    }

    private void Write(DemoTask from, Company? company, Dictionary<string, Person> people, Dictionary<string, Deal> deals)
    {
        var created = Moment(from.Created, "09:45");
        var task = TaskItem.Create(
            account.Id, from.Title, _today.AddDays(from.DueIn), company?.Id, from.With is null ? null : people[from.With].Id,
            from.Deal is null ? null : deals[from.Deal].Id, byUserId: users[from.By].Id);
        task.AssignTo(users[from.For].Id);
        var changed = created;
        if (from.Done is { } done)
        {
            changed = Moment(done, "16:00");
            task.Complete(changed, users[from.For].Id);
        }

        Add(task, created, changed);
    }

    private void Add<T>(T row, DateTime created, DateTime updated)
        where T : BaseEntity
    {
        db.WrittenEarlier[row.Id] = (created, updated);
        db.Set<T>().Add(row);
    }

    /// <summary>
    /// That time of that day, as a clock in the account's time zone shows it. What happened today is always in the past: for
    /// somebody who looks around before the morning of the story is over, all of it happened in the last 40 minutes, in the same
    /// order; just after midnight, in the minutes since midnight.
    /// </summary>
    private DateTime Moment(int daysAgo, string at)
    {
        var start = AccountCalendar.StartOfDay(_today.AddDays(-daysAgo), account.TimeZoneId);
        var time = TimeOfDay(at);
        var (first, last) = Morning.Value;
        if (daysAgo > 0 || start + last < utcNow.AddMinutes(-10))
        {
            return start + time;
        }

        var sinceMidnight = utcNow - start;
        var room = sinceMidnight < TimeSpan.FromMinutes(40) ? sinceMidnight : TimeSpan.FromMinutes(40);
        return utcNow - (room * (0.25 + (0.75 * ((last - time) / (last - first)))));
    }

    private static TimeSpan TimeOfDay(string at) => TimeOnly.ParseExact(at, "HH:mm").ToTimeSpan();
}

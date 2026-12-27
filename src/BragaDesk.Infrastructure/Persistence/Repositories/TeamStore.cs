using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Contacts;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Messages;
using BragaDesk.Domain.Today;
using BragaDesk.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

/// <summary>
/// The only place that reads users as a set. They are outside the tenant filter, so <see cref="Members"/> names the account by
/// hand, always the one of the token: without one it holds nobody.
/// </summary>
public sealed class TeamStore(AppDbContext db, ITenantContext tenant) : ITeamStore
{
    // More than enough to find the latest of each teammate.
    private const int MostContacts = 200;

    private IQueryable<AppUser> Members => db.Users.AsNoTracking().Where(u => tenant.AccountId != null && u.AccountId == tenant.AccountId);

    public async Task<IReadOnlyList<TeamMember>> GetMembersAsync(CancellationToken cancellationToken) =>
        await Members.OrderBy(u => u.Name).ThenBy(u => u.Id).Select(u => new TeamMember(u.Id, u.Name, u.DeactivatedUtc == null)).ToListAsync(cancellationToken);

    public Task<bool> IsMemberAsync(Guid userId, CancellationToken cancellationToken) => Members.AnyAsync(u => u.Id == userId && u.DeactivatedUtc == null, cancellationToken);

    public async Task<TodayTeam?> GetTodayTeamAsync(CancellationToken cancellationToken)
    {
        var users = await Members.OrderBy(u => u.Name).ThenBy(u => u.Id).Select(u => new { u.Id, u.Name, u.TodayShowsEverybody, IsActive = u.DeactivatedUtc == null }).ToListAsync(cancellationToken);
        return tenant.UserId is { } me
            ? new TodayTeam(me, users.Any(u => u.Id == me && u.TodayShowsEverybody), users.ConvertAll(u => new UserFact(u.Id, u.Name, u.IsActive)))
            : null;
    }

    public async Task<bool> ShowEverybodyAsync(bool everybody, CancellationToken cancellationToken) =>
        await Members.Where(u => u.Id == tenant.UserId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.TodayShowsEverybody, everybody), cancellationToken) == 1;

    public Task TakeChargeAsync(Activity activity, CancellationToken cancellationToken) => FirstContact.TakeChargeAsync(db, activity, cancellationToken);

    public async Task<TeammateFacts> GetTeammateFactsAsync(
        Guid? companyId, Guid? personId, string? address, DateTime sinceUtc, CancellationToken cancellationToken)
    {
        var me = tenant.UserId;
        var everybody = await GetMembersAsync(cancellationToken);
        var names = everybody.ToDictionary(m => m.Id, m => m.Name); // also who left: what they did a week ago still counts
        if (me is null || everybody.Count(m => m.IsActive) < 2)
        {
            return new TeammateFacts(null, []);
        }

        var inCharge = companyId is not null
            ? await db.Companies.Where(c => c.Id == companyId).Select(c => c.InChargeUserId).FirstOrDefaultAsync(cancellationToken)
            : await db.People.Where(p => p.Id == personId).Select(p => p.InChargeUserId).FirstOrDefaultAsync(cancellationToken);

        var people = await db.People.Where(p => companyId != null ? p.CompanyId == companyId : p.Id == personId)
            .Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);
        var personIds = people.Keys.Select(id => (Guid?)id).ToList();
        var dealIds = await db.Deals.Where(d => (companyId != null && d.CompanyId == companyId) || personIds.Contains(d.PersonId))
            .Select(d => (Guid?)d.Id).ToListAsync(cancellationToken);

        var activities = await db.Activities
            .Where(a => a.OccurredUtc >= sinceUtc && a.ByUserId != null && a.ByUserId != me
                && a.Direction == ActivityDirection.Outbound && !a.IsImported && !a.IsNoContact
                && ((companyId != null && a.CompanyId == companyId) || personIds.Contains(a.PersonId) || dealIds.Contains(a.DealId)))
            .OrderByDescending(a => a.OccurredUtc).ThenBy(a => a.Id)
            .Take(MostContacts)
            .Select(a => new { a.Id, UserId = a.ByUserId!.Value, a.Type, a.OccurredUtc, a.PersonId })
            .ToListAsync(cancellationToken);

        // Also the ones not on the timeline yet: still on their way, of unknown outcome, or to this address under another name.
        var wanted = address?.ToLowerInvariant();
        var emails = await db.SentEmails
            .Where(e => e.StartedUtc >= sinceUtc && e.UserId != me && e.Kind == EmailKind.Message && e.Status != EmailStatus.Failed && e.BouncedUtc == null
                && ((companyId != null && e.CompanyId == companyId) || personIds.Contains(e.PersonId) || (wanted != null && e.ToAddress.ToLower() == wanted)))
            .OrderByDescending(e => e.StartedUtc).ThenBy(e => e.Id)
            .Take(MostContacts)
            .Select(e => new { e.Id, e.UserId, Utc = e.AcceptedUtc ?? e.StartedUtc, e.PersonId, e.ActivityId })
            .ToListAsync(cancellationToken);

        // An email keeps its own id once it is logged, so it is not taken for a second contact.
        var logged = emails.Select(e => e.ActivityId).OfType<Guid>().ToHashSet();
        string? With(Guid? id) => id is { } person ? MessageText.FirstName(people.GetValueOrDefault(person)) : null;
        var contacts = emails.Select(e => (e.Id, e.UserId, Type: ActivityType.Email, e.Utc, With: With(e.PersonId)))
            .Concat(activities.Where(a => !logged.Contains(a.Id)).Select(a => (a.Id, a.UserId, a.Type, Utc: a.OccurredUtc, With: With(a.PersonId))))
            .Where(c => names.ContainsKey(c.UserId))
            .Select(c => new TeamContact(c.Id, c.UserId, names[c.UserId], c.Type, c.Utc, c.With))
            .ToList();
        return new TeammateFacts(
            inCharge is { } user && user != me && everybody.Any(m => m.Id == user && m.IsActive) && names.TryGetValue(user, out var name) ? new InCharge(user, name) : null, contacts);
    }

    public Task WaitForTurnAsync(CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"contact:" + tenant.AccountId}, 0))", cancellationToken);
}

/// <summary>"Whoever contacts them first is in charge", also for an email recorded when nobody is signed in.</summary>
internal static class FirstContact
{
    // Every filter is lifted because of that; the account is the activity's own, which never comes from outside. As plain
    // updates of the one column: "last changed" stays, and "only if nobody is" is decided by the database.
    public static async Task TakeChargeAsync(AppDbContext db, Activity activity, CancellationToken ct)
    {
        // Not somebody who was removed: an email of theirs can still be recorded after that.
        if (activity.ByUserId is not { } user || !ContactRules.IsOurContact(activity.Direction, activity.IsImported, activity.IsNoContact)
            || !await db.Users.AnyAsync(u => u.Id == user && u.DeactivatedUtc == null, ct))
        {
            return;
        }

        var companies = new List<Guid?> { activity.CompanyId };
        var people = new List<Guid?> { activity.PersonId };
        if (activity.DealId is { } dealId
            && await db.Deals.IgnoreQueryFilters().Where(d => d.AccountId == activity.AccountId && d.Id == dealId)
                .Select(d => new { d.CompanyId, d.PersonId }).FirstOrDefaultAsync(ct) is { } deal)
        {
            companies.Add(deal.CompanyId);
            people.Add(deal.CompanyId is null ? deal.PersonId : null);
        }

        var found = await db.People.IgnoreQueryFilters().Where(p => p.AccountId == activity.AccountId && people.Contains(p.Id))
            .Select(p => new { p.Id, p.CompanyId }).ToListAsync(ct);
        companies.AddRange(found.Select(p => p.CompanyId));
        var companyIds = companies.OfType<Guid>().Distinct().ToList();
        var alone = found.Where(p => p.CompanyId is null).Select(p => p.Id).ToList();
        if (companyIds.Count > 0)
        {
            await db.Companies.IgnoreQueryFilters()
                .Where(c => c.AccountId == activity.AccountId && companyIds.Contains(c.Id) && c.InChargeUserId == null)
                .ExecuteUpdateAsync(set => set.SetProperty(c => c.InChargeUserId, user), ct);
        }

        if (alone.Count > 0)
        {
            await db.People.IgnoreQueryFilters()
                .Where(p => p.AccountId == activity.AccountId && alone.Contains(p.Id) && p.InChargeUserId == null)
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.InChargeUserId, user), ct);
        }
    }
}

/// <summary>Who is in charge, in SQL: a person's company decides for them, and a deal follows its company, else its person.</summary>
internal static class InChargeFilters
{
    public static IQueryable<Company> InChargeIs(this IQueryable<Company> companies, Guid? userId) => companies.Where(c => c.InChargeUserId == userId);

    // Asked as "is it in this set of companies", like every filter that depends on the company (see PersonRepository).
    public static IQueryable<Person> InChargeIs(this IQueryable<Person> people, AppDbContext db, Guid? userId)
    {
        var all = db.Companies.Select(c => c.Id);
        var theirs = db.Companies.Where(c => c.InChargeUserId == userId).Select(c => c.Id);
        return people.Where(p => (p.CompanyId != null && theirs.Contains(p.CompanyId.Value))
                                 || (p.InChargeUserId == userId && (p.CompanyId == null || !all.Contains(p.CompanyId.Value))));
    }

    public static IQueryable<Deal> InChargeIs(this IQueryable<Deal> deals, AppDbContext db, Guid? userId)
    {
        var companies = db.Companies.Where(c => c.InChargeUserId == userId).Select(c => c.Id);
        var people = db.People.InChargeIs(db, userId).Select(p => p.Id);
        return deals.Where(d => (d.CompanyId != null && companies.Contains(d.CompanyId.Value))
                                || (d.CompanyId == null && d.PersonId != null && people.Contains(d.PersonId.Value)));
    }
}

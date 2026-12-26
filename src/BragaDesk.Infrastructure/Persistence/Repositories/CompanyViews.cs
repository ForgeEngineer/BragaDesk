using BragaDesk.Application.Features.Companies;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

/// <summary>
/// The preset views and the reachable filter as SQL conditions. Contact history is every Inbound/Outbound activity
/// linked to the company, its current people or its deals (as in the timeline); Internal notes are not contact.
/// </summary>
internal static class CompanyViews
{
    /// <param name="sets">From <see cref="LoadViewSetsAsync"/>, for this view or for all of them.</param>
    public static IQueryable<Company> InView(this IQueryable<Company> companies, CompanyView view, CompanyViewSets sets) => view switch
    {
        CompanyView.NeverContacted => companies.Where(c => !c.DoNotContact && !sets.Contacted.Contains(c.Id)),
        CompanyView.WaitingOnReply => companies.Where(c => !c.DoNotContact && sets.WaitingOnReply.Contains(c.Id)),
        CompanyView.ActiveDeal => companies.Where(c => sets.WithOpenDeal.Contains(c.Id)),
        CompanyView.Customers => companies.Where(c => c.Status == RelationshipStatus.Customer),
        _ => throw new ArgumentOutOfRangeException(nameof(view), view, "Unknown company view."),
    };

    /// <summary>
    /// The companies behind the views, found before the companies themselves are filtered. In one statement PostgreSQL looks
    /// for them again for every company when it has no statistics. Null: for every view.
    /// </summary>
    public static async Task<CompanyViewSets> LoadViewSetsAsync(this AppDbContext db, CompanyView? view, CancellationToken ct)
    {
        var sets = view is null or CompanyView.NeverContacted or CompanyView.WaitingOnReply
            ? await ContactHistoryAsync(db, ct)
            : new CompanyViewSets([], [], []);
        return view is null or CompanyView.ActiveDeal
            ? sets with
            {
                WithOpenDeal = await db.Deals
                    .Where(d => d.CompanyId != null && d.Stage != DealStage.Won && d.Stage != DealStage.Lost)
                    .Select(d => d.CompanyId!.Value)
                    .Distinct()
                    .ToListAsync(ct),
            }
            : sets;
    }

    public static IQueryable<Company> Reachable(this IQueryable<Company> companies, AppDbContext db, bool reachable) =>
        companies.Where(c =>
            (c.Phone != null
             || c.Email != null
             || db.People.Any(p => p.CompanyId == c.Id && (p.Email != null || p.Phone != null || p.LinkedInUrl != null))) == reachable);

    /// <summary>
    /// Do Not Contact is never "best to contact". IN one set of company ids, not a lookup per company, for the same reason as
    /// below.
    /// </summary>
    public static IOrderedQueryable<Company> BestContactFirst(this IQueryable<Company> companies, AppDbContext db)
    {
        var reachable = db.People.Where(p => p.CompanyId != null && (p.Email != null || p.Phone != null || p.LinkedInUrl != null));
        var byPrimaryContact = reachable.Where(p => p.IsPrimaryContact && !p.DoNotContact).Select(p => p.CompanyId!.Value);
        var byAnyone = reachable.Select(p => p.CompanyId!.Value);

        return companies.OrderBy(c =>
            c.DoNotContact ? 2
            : byPrimaryContact.Contains(c.Id) ? 0
            : c.Phone != null || c.Email != null || byAnyone.Contains(c.Id) ? 1
            : 2);
    }

    /// <summary>Which companies of the page were ever in contact with us, or have an open deal.</summary>
    public static async Task<HashSet<Guid>> WithContactOrOpenDealAsync(this AppDbContext db, CompanyLinks links, CancellationToken ct)
    {
        var (companies, people, deals) = (links.CompanyIds, links.PersonIds, links.DealIds);
        var contacts = await ContactActivities(db)
            .Where(a => (a.CompanyId != null && companies.Contains(a.CompanyId.Value))
                        || (a.PersonId != null && people.Contains(a.PersonId.Value))
                        || (a.DealId != null && deals.Contains(a.DealId.Value)))
            .Select(a => new { a.CompanyId, a.PersonId, a.DealId })
            .Distinct()
            .ToListAsync(ct);

        return [.. links.WithOpenDeal, .. contacts.SelectMany(a => links.OwnersOf(a.CompanyId, a.PersonId, a.DealId))];
    }

    /// <summary>The same for people: contact logged with them, or an open deal with them.</summary>
    public static IQueryable<Guid> PeopleWithContactOrOpenDeal(this AppDbContext db, IReadOnlyList<Guid> ids) =>
        ContactActivities(db).Where(a => a.PersonId != null).Select(a => a.PersonId!.Value)
            .Concat(db.Deals.Where(d => d.PersonId != null && d.Stage != DealStage.Won && d.Stage != DealStage.Lost).Select(d => d.PersonId!.Value))
            .Where(id => ids.Contains(id))
            .Distinct();

    // ContactRules.IsContact, in SQL.
    private static IQueryable<Activity> ContactActivities(AppDbContext db) =>
        db.Activities.Where(a => !a.IsImported && !a.IsNoContact && (a.Direction == ActivityDirection.Inbound || a.Direction == ActivityDirection.Outbound));

    /// <summary>
    /// The account's contact history by company: two queries, each a single pass over its tables, put together here. As one
    /// SQL statement it joins and groups the history, and on tables without statistics (their state right after a first
    /// import) PostgreSQL repeated that work for every company: up to 2 seconds, and over 30 as correlated NOT EXISTS.
    /// </summary>
    private static async Task<CompanyViewSets> ContactHistoryAsync(AppDbContext db, CancellationToken ct)
    {
        var contacts = await ContactActivities(db)
            .GroupBy(a => new { a.CompanyId, a.PersonId, a.DealId })
            .Select(g => new
            {
                g.Key.CompanyId,
                g.Key.PersonId,
                g.Key.DealId,
                LastOutbound = g.Max(a => a.Direction == ActivityDirection.Outbound ? (DateTime?)a.OccurredUtc : null),
                LastInbound = g.Max(a => a.Direction == ActivityDirection.Inbound ? (DateTime?)a.OccurredUtc : null),
            })
            .ToListAsync(ct);

        // Current people and deals only; an id is never both.
        var companyOf = await db.People.Where(p => p.CompanyId != null).Select(p => new { p.Id, CompanyId = p.CompanyId!.Value })
            .Concat(db.Deals.Where(d => d.CompanyId != null).Select(d => new { d.Id, CompanyId = d.CompanyId!.Value }))
            .ToDictionaryAsync(x => x.Id, x => x.CompanyId, ct);

        var last = new Dictionary<Guid, (DateTime? Outbound, DateTime? Inbound)>();
        foreach (var contact in contacts)
        {
            Guid?[] owners = [contact.CompanyId, CompanyOf(contact.PersonId), CompanyOf(contact.DealId)];
            foreach (var owner in owners.OfType<Guid>())
            {
                var (outbound, inbound) = last.GetValueOrDefault(owner);
                last[owner] = (Later(outbound, contact.LastOutbound), Later(inbound, contact.LastInbound));
            }
        }

        // A reply logged at the same instant as our last message counts as answered.
        return new CompanyViewSets(
            [.. last.Keys],
            [.. last.Where(x => x.Value.Outbound is { } sent && (x.Value.Inbound is not { } reply || sent > reply)).Select(x => x.Key)],
            WithOpenDeal: []);

        Guid? CompanyOf(Guid? linkId) => linkId is { } id && companyOf.TryGetValue(id, out var company) ? company : null;

        static DateTime? Later(DateTime? a, DateTime? b) => a is null || b > a ? b : a;
    }
}

/// <summary>Ids of the companies ever in contact with us, of those whose latest contact is ours, and of those with an open deal.</summary>
internal sealed record CompanyViewSets(IReadOnlyList<Guid> Contacted, IReadOnlyList<Guid> WaitingOnReply, IReadOnlyList<Guid> WithOpenDeal);

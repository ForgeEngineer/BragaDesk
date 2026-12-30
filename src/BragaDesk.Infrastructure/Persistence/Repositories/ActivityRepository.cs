using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

/// <summary>Activities, always newest first (OccurredUtc, then Id).</summary>
public sealed class ActivityRepository(AppDbContext db, ITenantContext tenant) : IActivityRepository
{
    public Task<PagedResult<ActivityDto>> GetPagedAsync(
        ActivityListFilter filter,
        PaginationRequest paging,
        CancellationToken cancellationToken)
    {
        var query = db.Activities.AsNoTracking();

        if (paging.Search is { } search)
        {
            var pattern = SearchPattern.Contains(search);
            query = query.Where(a => EF.Functions.ILike(a.Summary, pattern, SearchPattern.Escape));
        }

        if (filter.CompanyId is { } companyId)
        {
            query = query.Where(a => a.CompanyId == companyId);
        }

        if (filter.PersonId is { } personId)
        {
            query = query.Where(a => a.PersonId == personId);
        }

        if (filter.DealId is { } dealId)
        {
            query = query.Where(a => a.DealId == dealId);
        }

        if (filter.Type is { } type)
        {
            query = query.Where(a => a.Type == type);
        }

        if (filter.Direction is { } direction)
        {
            query = query.Where(a => a.Direction == direction);
        }

        if (filter.By is { } by)
        {
            query = query.Where(a => a.ByUserId == by);
        }

        if (filter.Imported is { } imported)
        {
            query = query.Where(a => a.IsImported == imported);
        }

        if (filter.From is { } from)
        {
            query = query.Where(a => a.OccurredUtc >= from);
        }

        if (filter.To is { } to)
        {
            query = query.Where(a => a.OccurredUtc < to);
        }

        return PageAsync(query, paging, cancellationToken);
    }

    public Task<PagedResult<ActivityDto>> GetCompanyTimelineAsync(
        Guid companyId,
        PaginationRequest paging,
        CancellationToken cancellationToken)
    {
        // Current, non-deleted people and deals of the company (the filtered sets).
        var personIds = db.People.Where(p => p.CompanyId == companyId).Select(p => (Guid?)p.Id);
        var dealIds = db.Deals.Where(d => d.CompanyId == companyId).Select(d => (Guid?)d.Id);

        var query = db.Activities.AsNoTracking().Where(a =>
            a.CompanyId == companyId
            || (a.PersonId != null && personIds.Contains(a.PersonId))
            || (a.DealId != null && dealIds.Contains(a.DealId)));

        return PageAsync(query, paging, cancellationToken);
    }

    public async Task<ActivityDto?> GetDtoAsync(Guid id, CancellationToken cancellationToken)
    {
        var activity = await Project(db.Activities.AsNoTracking().Where(a => a.Id == id)).FirstOrDefaultAsync(cancellationToken);
        return activity is null ? null : (await WithNamesAsync([activity], cancellationToken))[0];
    }

    public Task<Activity?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.Activities.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);

    public async Task<IReadOnlyList<Activity>> GetAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        ids.Count == 0 ? [] : await db.Activities.Where(a => ids.Contains(a.Id)).ToListAsync(cancellationToken);

    public void Add(Activity activity) => db.Activities.Add(activity);

    // Without the names and the email: see WithNamesAsync.
    private static IQueryable<ActivityDto> Project(IQueryable<Activity> activities) =>
        activities.Select(a => new ActivityDto(
            a.Id, a.Type, a.Direction, a.OccurredUtc, a.Summary, a.CompanyId, a.PersonId, a.DealId, a.CreatedUtc)
        {
            IsImported = a.IsImported,
            IsNoContact = a.IsNoContact,
            ByUserId = a.ByUserId,
            NoReplyNeededUtc = a.NoReplyNeededUtc,
            NoReplyNeededByUserId = a.NoReplyNeededByUserId,
        });

    // One more query for the whole page, and two for its emails when there are any.
    private async Task<List<ActivityDto>> WithNamesAsync(List<ActivityDto> activities, CancellationToken ct)
    {
        var names = await RecordNames.LoadAsync(
            db, activities.Select(a => a.CompanyId), activities.Select(a => a.PersonId), activities.Select(a => a.DealId), ct);
        var me = tenant.UserId;
        var emailed = activities.Where(a => a is { Type: ActivityType.Email, Direction: ActivityDirection.Outbound }).Select(a => (Guid?)a.Id).ToList();
        var emails = emailed.Count == 0
            ? []
            : await db.SentEmails.AsNoTracking().Where(e => emailed.Contains(e.ActivityId))
                .Select(e => new { ActivityId = e.ActivityId!.Value, e.Id, Subject = e.AnswersId == null || e.UserId != me ? null : e.Subject })
                .ToDictionaryAsync(e => e.ActivityId, ct);

        // Messages from a mailbox are only for the user it belongs to: for anybody else there was an email, and no more.
        var fromMailbox = activities.Where(a => a.Type == ActivityType.Email && !emails.ContainsKey(a.Id)).Select(a => (Guid?)a.Id).ToList();
        var received = fromMailbox.Count == 0
            ? []
            : await db.ReceivedEmails.AsNoTracking().Where(r => r.UserId == me && fromMailbox.Contains(r.ActivityId))
                .Select(r => new { ActivityId = r.ActivityId!.Value, r.Id, r.Subject })
                .ToDictionaryAsync(r => r.ActivityId, ct);
        return activities.ConvertAll(a => a with
        {
            EmailId = emails.GetValueOrDefault(a.Id)?.Id,
            ReplyId = received.GetValueOrDefault(a.Id)?.Id,
            Subject = received.GetValueOrDefault(a.Id)?.Subject is { Length: > 0 } theirs ? theirs : emails.GetValueOrDefault(a.Id)?.Subject,
            CompanyName = names.Of(a.CompanyId),
            PersonName = names.Of(a.PersonId),
            DealTitle = names.Of(a.DealId),
        });
    }

    private async Task<PagedResult<ActivityDto>> PageAsync(
        IQueryable<Activity> query,
        PaginationRequest paging,
        CancellationToken cancellationToken)
    {
        var total = await query.CountAsync(cancellationToken);
        if (total == 0)
        {
            return PagedResult<ActivityDto>.Empty(paging);
        }

        var items = await Project(query
                .OrderByDescending(a => a.OccurredUtc).ThenByDescending(a => a.Id)
                .Skip(paging.Skip)
                .Take(paging.PageSize))
            .ToListAsync(cancellationToken);

        return new PagedResult<ActivityDto>(await WithNamesAsync(items, cancellationToken), paging.Page, paging.PageSize, total);
    }
}

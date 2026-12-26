using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Templates;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

public sealed class MessageTemplateRepository(AppDbContext db) : IMessageTemplateRepository
{
    public async Task<PagedResult<MessageTemplateDto>> GetPagedAsync(MessageChannel? channel, PaginationRequest paging, CancellationToken cancellationToken)
    {
        var query = db.MessageTemplates.AsNoTracking();
        if (channel is not null)
        {
            query = query.Where(t => t.Channel == channel);
        }

        if (paging.Search is { } search)
        {
            var pattern = SearchPattern.Contains(search);
            query = query.Where(t => EF.Functions.ILike(t.Name, pattern, SearchPattern.Escape));
        }

        var total = await query.CountAsync(cancellationToken);
        if (total == 0)
        {
            return PagedResult<MessageTemplateDto>.Empty(paging);
        }

        // The channel first, so the emails are together; the id keeps paging stable.
        var sorted = paging.SortDescending
            ? query.OrderByDescending(t => t.Channel).ThenByDescending(t => t.Name).ThenByDescending(t => t.Id)
            : query.OrderBy(t => t.Channel).ThenBy(t => t.Name).ThenBy(t => t.Id);
        var items = await sorted
            .Skip(paging.Skip)
            .Take(paging.PageSize)
            .Select(t => new MessageTemplateDto(t.Id, t.Name, t.Channel, t.Subject, t.Body, t.CreatedUtc, t.UpdatedUtc) { UseAsWritten = t.UseAsWritten })
            .ToListAsync(cancellationToken);
        return new PagedResult<MessageTemplateDto>(items, paging.Page, paging.PageSize, total);
    }

    public Task<MessageTemplate?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        db.MessageTemplates.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

    public Task<bool> AnyAsync(CancellationToken cancellationToken) => db.MessageTemplates.AnyAsync(cancellationToken);

    public void Add(MessageTemplate template) => db.MessageTemplates.Add(template);
}

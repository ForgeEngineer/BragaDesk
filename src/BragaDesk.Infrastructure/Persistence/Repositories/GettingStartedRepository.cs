using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence.Repositories;

public sealed class GettingStartedRepository(AppDbContext db) : IGettingStartedRepository
{
    // One short question at a time: each stops at the first row, and none joins anything.
    public async Task<GettingStartedFacts> GetAsync(Guid userId, CancellationToken cancellationToken) => new(
        MailboxConnected: await db.Mailboxes.AnyAsync(m => m.UserId == userId && m.ProtectedPassword != null, cancellationToken),
        TemplateChecked: await db.MessageTemplates.AnyAsync(t => t.Channel == MessageChannel.Email && t.CheckedUtc != null, cancellationToken),
        HasCompany: await db.Companies.AnyAsync(cancellationToken),
        ContactMade: await db.Activities.AnyAsync(
            a => a.Direction == ActivityDirection.Outbound && !a.IsNoContact && !a.IsImported, cancellationToken));
}

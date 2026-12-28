using BragaDesk.Application.Common.Diagnostics;
using BragaDesk.Application.Features.Demo;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Entities;
using BragaDesk.Infrastructure.Identity;
using BragaDesk.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BragaDesk.Infrastructure.Demo;

/// <summary>
/// The only code that really deletes accounts. Three things must be true, and the first two are asked in the very statement
/// that picks an account: its end has passed, this database has the mark of the demo, and the app runs as the demo.
/// <para>
/// One account is one transaction. Interrupted, it is as if that one had not been started. Two at once never take the same one:
/// each skips what the other has locked.
/// </para>
/// </summary>
public sealed class DemoCleanup(IServiceScopeFactory scopes, DemoMode mode, IClock clock, ILogger<DemoCleanup> logger) : IDemoCleanup
{
    /// <summary>
    /// Every table with rows of an account, in an order the foreign keys allow. A new table has to be added here:
    /// <c>DemoCleanupTests</c> fails until it is.
    /// </summary>
    public static IReadOnlyList<(Type Row, Func<AppDbContext, Guid, CancellationToken, Task> Delete)> Steps { get; } =
    [
        // The two point at each other: a reply at our email, and our answer at the reply.
        (typeof(ReceivedEmail), async (db, id, ct) =>
        {
            await db.SentEmails.IgnoreQueryFilters().Where(e => e.AccountId == id && e.AnswersId != null).ExecuteUpdateAsync(s => s.SetProperty(e => e.AnswersId, (Guid?)null), ct);
            await db.ReceivedEmails.IgnoreQueryFilters().Where(r => r.AccountId == id).ExecuteDeleteAsync(ct);
        }),
        (typeof(SentEmail), (db, id, ct) => db.SentEmails.IgnoreQueryFilters().Where(e => e.AccountId == id).ExecuteDeleteAsync(ct)),
        (typeof(MailPosition), (db, id, ct) => db.MailPositions.IgnoreQueryFilters().Where(p => p.AccountId == id).ExecuteDeleteAsync(ct)),
        (typeof(Mailbox), (db, id, ct) => db.Mailboxes.IgnoreQueryFilters().Where(m => m.AccountId == id).ExecuteDeleteAsync(ct)),
        (typeof(AiUsage), (db, id, ct) => db.AiUsages.IgnoreQueryFilters().Where(u => u.AccountId == id).ExecuteDeleteAsync(ct)),
        (typeof(Snooze), (db, id, ct) => db.Snoozes.IgnoreQueryFilters().Where(s => s.AccountId == id).ExecuteDeleteAsync(ct)),
        (typeof(MessageTemplate), (db, id, ct) => db.MessageTemplates.IgnoreQueryFilters().Where(t => t.AccountId == id).ExecuteDeleteAsync(ct)),
        (typeof(TaskItem), (db, id, ct) => db.Tasks.IgnoreQueryFilters().Where(t => t.AccountId == id).ExecuteDeleteAsync(ct)),
        (typeof(Activity), (db, id, ct) => db.Activities.IgnoreQueryFilters().Where(a => a.AccountId == id).ExecuteDeleteAsync(ct)),
        (typeof(Deal), (db, id, ct) => db.Deals.IgnoreQueryFilters().Where(d => d.AccountId == id).ExecuteDeleteAsync(ct)),
        (typeof(Person), (db, id, ct) => db.People.IgnoreQueryFilters().Where(p => p.AccountId == id).ExecuteDeleteAsync(ct)),
        (typeof(Company), (db, id, ct) => db.Companies.IgnoreQueryFilters().Where(c => c.AccountId == id).ExecuteDeleteAsync(ct)),
        (typeof(TeamLink), (db, id, ct) => db.TeamLinks.IgnoreQueryFilters().Where(l => l.AccountId == id).ExecuteDeleteAsync(ct)),

        // One statement: PostgreSQL looks at the links between the tokens only at its end.
        (typeof(RefreshToken), (db, id, ct) => db.RefreshTokens.Where(t => db.Users.Any(u => u.Id == t.UserId && u.AccountId == id)).ExecuteDeleteAsync(ct)),
        (typeof(IdentityUserClaim<Guid>), (db, id, ct) => db.UserClaims.Where(c => db.Users.Any(u => u.Id == c.UserId && u.AccountId == id)).ExecuteDeleteAsync(ct)),
        (typeof(IdentityUserLogin<Guid>), (db, id, ct) => db.UserLogins.Where(l => db.Users.Any(u => u.Id == l.UserId && u.AccountId == id)).ExecuteDeleteAsync(ct)),
        (typeof(IdentityUserToken<Guid>), (db, id, ct) => db.UserTokens.Where(t => db.Users.Any(u => u.Id == t.UserId && u.AccountId == id)).ExecuteDeleteAsync(ct)),
        (typeof(IdentityUserRole<Guid>), (db, id, ct) => db.UserRoles.Where(r => db.Users.Any(u => u.Id == r.UserId && u.AccountId == id)).ExecuteDeleteAsync(ct)),
        (typeof(AppUser), (db, id, ct) => db.Users.Where(u => u.AccountId == id).ExecuteDeleteAsync(ct)),
        (typeof(Account), (db, id, ct) => db.Accounts.Where(a => a.Id == id).ExecuteDeleteAsync(ct)),
    ];

    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        if (!mode.IsOn)
        {
            return 0;
        }

        var failed = new List<Guid>();
        var deleted = 0;
        while (!cancellationToken.IsCancellationRequested && await DeleteOneAsync(failed, cancellationToken) is { } worked)
        {
            deleted += worked ? 1 : 0;
        }

        return deleted;
    }

    /// <summary>Null: there is none left. False: this one could not be deleted, so this run leaves it alone.</summary>
    private async Task<bool?> DeleteOneAsync(List<Guid> failed, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var now = clock.UtcNow;
        var skip = failed.ToArray();
        var found = await db.Database.SqlQuery<Guid>(
            $"""
            SELECT a."Id" AS "Value" FROM "Accounts" a
            WHERE a."EndsUtc" <= {now} AND EXISTS (SELECT 1 FROM "DemoMarks") AND a."Id" <> ALL ({skip})
            ORDER BY a."EndsUtc" LIMIT 1 FOR UPDATE SKIP LOCKED
            """).ToListAsync(ct);
        if (found.Count == 0)
        {
            return null;
        }

        try
        {
            foreach (var step in Steps)
            {
                await step.Delete(db, found[0], ct);
            }

            await transaction.CommitAsync(ct);
            return true;
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            // Something was still being saved in it. It is refused everywhere already, and the next run takes it.
            logger.LogWarning("A demo account could not be deleted yet; the next run tries again. {Exception}", SafeException.Describe(e));
            failed.Add(found[0]);
            return false;
        }
    }
}

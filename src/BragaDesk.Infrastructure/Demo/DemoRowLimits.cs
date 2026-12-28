using BragaDesk.Application.Features.Demo;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Infrastructure.Identity;
using BragaDesk.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace BragaDesk.Infrastructure.Demo;

/// <summary>
/// Registered only in the demo. Looks at what is about to be saved, so no way of adding rows can be forgotten: the forms, an
/// import, a reply, "What happened?".
/// </summary>
public sealed class DemoRowLimits : SaveChangesInterceptor
{
    /// <summary>How many rows one account may have. <c>DemoLimitTests</c> fails for a new table that is neither here nor in <see cref="Unlimited"/>.</summary>
    public static IReadOnlyDictionary<Type, (int Most, string Things)> Limits { get; } = new Dictionary<Type, (int, string)>
    {
        [typeof(Company)] = (DemoLimits.Companies, "companies"),
        [typeof(Person)] = (DemoLimits.Contacts, "people"),
        [typeof(Deal)] = (DemoLimits.Deals, "deals"),
        [typeof(Activity)] = (DemoLimits.Activities, "calls, emails, meetings and notes"),
        [typeof(TaskItem)] = (DemoLimits.Tasks, "tasks"),
        [typeof(MessageTemplate)] = (DemoLimits.Templates, "templates"),
        [typeof(SentEmail)] = (DemoLimits.Emails, "emails"),
        [typeof(TeamLink)] = (DemoLimits.Links, "invites and password links"),
        [typeof(Snooze)] = (DemoLimits.Snoozes, "entries put off"),
    };

    public static IReadOnlyDictionary<Type, string> Unlimited { get; } = new Dictionary<Type, string>
    {
        [typeof(Mailbox)] = "One per user.",
        [typeof(AiUsage)] = "Never written in the demo: its AI is made of prepared examples.",
        [typeof(ReceivedEmail)] = "No mailbox is read in the demo: only the sample data has one.",
        [typeof(MailPosition)] = "No mailbox is read in the demo.",
    };

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result) =>
        throw new NotSupportedException("The app only saves asynchronously.");

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        var db = (AppDbContext)eventData.Context!;
        var added = db.ChangeTracker.Entries().Where(e => e.State == EntityState.Added).Select(e => e.Entity).ToList();
        foreach (var rows in added.OfType<IAccountOwned>().Where(r => Limits.ContainsKey(r.GetType())).GroupBy(r => (Type: r.GetType(), r.AccountId)))
        {
            var (most, things) = Limits[rows.Key.Type];
            var id = rows.Key.AccountId;
            if (await CountAsync(db, rows.Key.Type, id, cancellationToken) + rows.Count() > most)
            {
                throw new DemoLimitException($"This demo account can hold {most:N0} {things}, also counting deleted ones. That would be more, so nothing was saved.");
            }
        }

        foreach (var userId in added.OfType<RefreshToken>().Select(t => t.UserId).Distinct())
        {
            if (await db.RefreshTokens.CountAsync(t => t.UserId == userId, cancellationToken) >= DemoLimits.SignIns)
            {
                throw new DemoLimitException("This demo account was opened too often. You can start a new one.");
            }
        }

        return result;
    }

    private static Task<int> CountAsync(AppDbContext db, Type type, Guid accountId, CancellationToken ct) =>
        type == typeof(Company) ? CountAsync<Company>(db, accountId, ct)
        : type == typeof(Person) ? CountAsync<Person>(db, accountId, ct)
        : type == typeof(Deal) ? CountAsync<Deal>(db, accountId, ct)
        : type == typeof(Activity) ? CountAsync<Activity>(db, accountId, ct)
        : type == typeof(TaskItem) ? CountAsync<TaskItem>(db, accountId, ct)
        : type == typeof(MessageTemplate) ? CountAsync<MessageTemplate>(db, accountId, ct)
        : type == typeof(SentEmail) ? CountAsync<SentEmail>(db, accountId, ct)
        : type == typeof(TeamLink) ? CountAsync<TeamLink>(db, accountId, ct)
        : type == typeof(Snooze) ? CountAsync<Snooze>(db, accountId, ct)
        : throw new InvalidOperationException($"{type.Name} has a limit, but nobody counts it.");

    private static Task<int> CountAsync<T>(AppDbContext db, Guid accountId, CancellationToken ct)
        where T : class, IAccountOwned =>
        db.Set<T>().IgnoreQueryFilters().CountAsync(r => r.AccountId == accountId, ct);
}

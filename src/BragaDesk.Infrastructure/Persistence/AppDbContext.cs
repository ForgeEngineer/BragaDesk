using System.Reflection;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Infrastructure.Demo;
using BragaDesk.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Persistence;

/// <summary>
/// The app's database, including the ASP.NET Core Identity tables (Guid keys). Identity's own types
/// (<see cref="AppUser"/>, roles, claims…) are not <see cref="IAccountOwned"/>, so the tenant filter does not touch them.
/// </summary>
public sealed class AppDbContext(DbContextOptions<AppDbContext> options, ITenantContext tenant)
    : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>(options), IUnitOfWork
{
    private static readonly MethodInfo ApplyTenantFilterMethod =
        typeof(AppDbContext).GetMethod(nameof(ApplyTenantFilter), BindingFlags.NonPublic | BindingFlags.Instance)!;

    private static readonly MethodInfo ApplySoftDeleteFilterMethod =
        typeof(AppDbContext).GetMethod(nameof(ApplySoftDeleteFilter), BindingFlags.NonPublic | BindingFlags.Static)!;

    public DbSet<Account> Accounts => Set<Account>();

    public DbSet<Company> Companies => Set<Company>();

    public DbSet<Person> People => Set<Person>();

    public DbSet<Deal> Deals => Set<Deal>();

    public DbSet<Activity> Activities => Set<Activity>();

    public DbSet<TaskItem> Tasks => Set<TaskItem>();

    public DbSet<Snooze> Snoozes => Set<Snooze>();

    public DbSet<AiUsage> AiUsages => Set<AiUsage>();

    public DbSet<MessageTemplate> MessageTemplates => Set<MessageTemplate>();

    public DbSet<Mailbox> Mailboxes => Set<Mailbox>();

    public DbSet<SentEmail> SentEmails => Set<SentEmail>();

    public DbSet<ReceivedEmail> ReceivedEmails => Set<ReceivedEmail>();

    public DbSet<MailPosition> MailPositions => Set<MailPosition>();

    public DbSet<TeamLink> TeamLinks => Set<TeamLink>();

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    public DbSet<DemoMark> DemoMarks => Set<DemoMark>();

    /// <summary>
    /// When rows were written and last changed, by id, for the invented history of the demo. The interceptor sets "now" for every other row.
    /// </summary>
    public Dictionary<Guid, (DateTime Created, DateTime Updated)> WrittenEarlier { get; } = [];

    /// <summary>
    /// The tenant the query filters use. A property, not a captured constant: EF re-reads it on every query,
    /// so one compiled model serves every account. Null (no account in the token) matches no rows.
    /// </summary>
    public Guid? CurrentAccountId => tenant.AccountId;

    public async Task<Result<T>> InTransactionAsync<T>(Func<Task<Result<T>>> work, CancellationToken cancellationToken)
    {
        // A command inside another one's transaction (the capture saves its parts that way): the outer one decides.
        if (Database.CurrentTransaction is not null)
        {
            return await work();
        }

        await using var transaction = await Database.BeginTransactionAsync(cancellationToken);
        var result = await work();
        if (result.IsSuccess)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return result; // not committed: disposing the transaction undoes everything
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Identity's model first, so the configurations below can adjust its tables.
        base.OnModelCreating(modelBuilder);

        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        foreach (var clrType in modelBuilder.Model.GetEntityTypes()
                     .Where(e => e.BaseType is null && !e.IsOwned())
                     .Select(e => e.ClrType))
        {
            if (typeof(IAccountOwned).IsAssignableFrom(clrType))
            {
                ApplyTenantFilterMethod.MakeGenericMethod(clrType).Invoke(this, [modelBuilder]);
            }

            if (typeof(ISoftDeletable).IsAssignableFrom(clrType))
            {
                ApplySoftDeleteFilterMethod.MakeGenericMethod(clrType).Invoke(null, [modelBuilder]);
            }
        }
    }

    // Fails closed: with no account in the token, CurrentAccountId is null and no row matches.
    private void ApplyTenantFilter<TEntity>(ModelBuilder modelBuilder)
        where TEntity : class, IAccountOwned =>
        modelBuilder.Entity<TEntity>().HasQueryFilter(
            QueryFilterNames.Tenant,
            e => CurrentAccountId != null && e.AccountId == CurrentAccountId);

    private static void ApplySoftDeleteFilter<TEntity>(ModelBuilder modelBuilder)
        where TEntity : class, ISoftDeletable =>
        modelBuilder.Entity<TEntity>().HasQueryFilter(QueryFilterNames.SoftDelete, e => !e.IsDeleted);
}

using System.Reflection;
using BragaDesk.Domain.Ai;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Identity;
using BragaDesk.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.IntegrationTests.Persistence;

/// <summary>
/// Proves that EVERY <see cref="IAccountOwned"/> entity is scoped to the caller's account and EVERY
/// <see cref="ISoftDeletable"/> entity hides deleted rows. Entity types are discovered by reflection, so a new
/// entity fails these tests until it is mapped and given a sample in <see cref="Samples"/>.
/// </summary>
public sealed class QueryFilterCoverageTests
{
    private static readonly DateTime At = new(2026, 12, 16, 15, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// One valid instance per owned entity type, for a given account. <c>parent</c> is a company already saved in
    /// that account, so entities that need a link have one. Add a line here for every new owned entity.
    /// </summary>
    internal static readonly Dictionary<Type, Func<Guid, Company, object>> Samples = new()
    {
        [typeof(Company)] = (accountId, _) => Company.Create(accountId, "Sample Co"),
        [typeof(Person)] = (accountId, parent) => Person.Create(accountId, "Sample Person", parent.Id),
        [typeof(Deal)] = (accountId, parent) => Deal.Create(accountId, "Sample Deal", parent.Id, null),
        [typeof(Activity)] = (accountId, parent) =>
            Activity.Create(accountId, ActivityType.Note, ActivityDirection.Internal, At, "Sample note", parent.Id),
        [typeof(TaskItem)] = (accountId, parent) => TaskItem.Create(accountId, "Sample task", null, parent.Id),
        [typeof(MessageTemplate)] = (accountId, _) => MessageTemplate.Create(accountId, "Sample", MessageChannel.LinkedIn, null, "Hi {FirstName}"),
        [typeof(Snooze)] = (accountId, parent) => Snooze.Create(accountId, parent.Id, null, TodayReason.Replied, new DateOnly(2026, 12, 20), At),
        [typeof(Mailbox)] = (accountId, _) => SampleMailbox(accountId),
        [typeof(SentEmail)] = (accountId, parent) => SentEmail.Create(
            SampleMailbox(accountId), Guid.NewGuid(), EmailKind.Message, "Sample Co", "sample@co.example", "Hello", "Hi", null, parent.Id, null, null, At),
        [typeof(MailPosition)] = (accountId, _) => SamplePosition(accountId),
        [typeof(ReceivedEmail)] = (accountId, parent) => SampleReceived(accountId, parent),
        [typeof(TeamLink)] = (accountId, _) => TeamLink.Invite(accountId, "new@x.example", UserRoles.Member, SampleUser(accountId).Id, RefreshTokenHasher.Hash(Guid.NewGuid().ToString()), At),
        [typeof(AiUsage)] = (accountId, _) => AiUsage.Create(accountId, AiFeature.Capture, "a-model", AiOutcome.Answered, new AiTokens(1, 1), 0.0001m, false, At),
    };

    /// <summary>
    /// Mapped types that carry an AccountId but are deliberately NOT under the tenant filter, with the reason.
    /// Anything else with an AccountId must have the filter.
    /// </summary>
    private static readonly Dictionary<Type, string> NotTenantFiltered = new()
    {
        [typeof(AppUser)] = "Sign-in finds the user by email before any account is known; users are read only through UserManager.",
    };

    public static TheoryData<string> AccountOwnedTypes() => Names(DomainTypes<IAccountOwned>());

    public static TheoryData<string> SoftDeletableTypes() => Names(DomainTypes<ISoftDeletable>());

    [Fact]
    public void Discovery_finds_the_known_entities()
    {
        // Guards the theories below against silently checking nothing.
        string[] softDeletable = [nameof(Activity), nameof(Company), nameof(Deal), nameof(MessageTemplate), nameof(Person), nameof(TaskItem)];
        Assert.Equal(softDeletable, DomainTypes<ISoftDeletable>().Select(t => t.Name));

        // App state and records of what happened, not user content: owned, but not soft-deletable.
        string[] others = [nameof(AiUsage), nameof(Mailbox), nameof(MailPosition), nameof(ReceivedEmail), nameof(SentEmail), nameof(Snooze), nameof(TeamLink)];
        Assert.Equal(softDeletable.Concat(others).Order(), DomainTypes<IAccountOwned>().Select(t => t.Name));
    }

    [Fact]
    public void Every_mapped_type_with_an_AccountId_is_tenant_filtered_unless_explicitly_excluded()
    {
        using var db = TestDb.CreateContext(accountId: null);

        var withAccountId = db.Model.GetEntityTypes()
            .Where(e => e.FindProperty(nameof(IAccountOwned.AccountId)) is not null)
            .ToList();

        // Guard: the exclusion list really is exercised.
        Assert.Contains(withAccountId, e => e.ClrType == typeof(AppUser));

        foreach (var entityType in withAccountId)
        {
            var filtered = entityType.GetDeclaredQueryFilters().Any(f => f.Key == QueryFilterNames.Tenant);
            if (NotTenantFiltered.TryGetValue(entityType.ClrType, out var reason))
            {
                Assert.False(filtered, $"{entityType.ClrType.Name} is listed as not tenant-filtered ({reason}) but has the filter.");
                Assert.False(
                    typeof(IAccountOwned).IsAssignableFrom(entityType.ClrType),
                    $"{entityType.ClrType.Name} is excluded from the tenant filter, so it must not claim IAccountOwned.");
            }
            else
            {
                Assert.True(filtered, $"{entityType.ClrType.Name} has an AccountId but no tenant filter. Make it IAccountOwned or list it in {nameof(NotTenantFiltered)} with a reason.");
            }
        }
    }

    [Theory]
    [MemberData(nameof(AccountOwnedTypes))]
    public void Every_account_owned_entity_is_mapped_with_the_tenant_filter_and_has_a_sample(string typeName)
    {
        var type = DomainType(typeName);
        using var db = TestDb.CreateContext(accountId: null);

        var entityType = db.Model.FindEntityType(type);
        Assert.True(entityType is not null, $"{type.Name} is not mapped in AppDbContext.");
        Assert.Contains(entityType.GetDeclaredQueryFilters(), f => f.Key == QueryFilterNames.Tenant);
        Assert.True(Samples.ContainsKey(type), $"Add a sample for {type.Name} to {nameof(QueryFilterCoverageTests)}.{nameof(Samples)}.");
    }

    [Theory]
    [MemberData(nameof(SoftDeletableTypes))]
    public void Every_soft_deletable_entity_is_mapped_with_the_soft_delete_filter(string typeName)
    {
        var type = DomainType(typeName);
        using var db = TestDb.CreateContext(accountId: null);

        var entityType = db.Model.FindEntityType(type);
        Assert.True(entityType is not null, $"{type.Name} is not mapped in AppDbContext.");
        Assert.Contains(entityType.GetDeclaredQueryFilters(), f => f.Key == QueryFilterNames.SoftDelete);
    }

    [Theory]
    [MemberData(nameof(AccountOwnedTypes))]
    public void Every_account_owned_entity_returns_only_the_callers_rows(string typeName)
    {
        var type = DomainType(typeName);
        var (mine, theirs) = (Account.Create("Mine"), Account.Create("Theirs"));
        var (myParent, theirParent) = (Company.Create(mine.Id, "My parent"), Company.Create(theirs.Id, "Their parent"));
        TestDb.Seed(mine, theirs, myParent, theirParent);
        var myRow = (IAccountOwned)Samples[type](mine.Id, myParent);
        var theirRow = (IAccountOwned)Samples[type](theirs.Id, theirParent);
        TestDb.Seed(myRow, theirRow);

        var tenant = new TestTenant { AccountId = mine.Id };
        using var db = TestDb.CreateContext(tenant);

        var visible = Load(db, type, ignoreFilters: []);
        Assert.NotEmpty(visible);
        Assert.All(visible, row => Assert.Equal(mine.Id, row.AccountId));
        Assert.Contains(visible, row => ((BaseEntity)row).Id == ((BaseEntity)myRow).Id);

        // The other account's row really is there: lifting only the tenant filter shows it.
        var unscoped = Load(db, type, ignoreFilters: [QueryFilterNames.Tenant]);
        Assert.Contains(unscoped, row => ((BaseEntity)row).Id == ((BaseEntity)theirRow).Id);

        // Same context, other tenant: the filter re-reads the account on every query.
        tenant.AccountId = theirs.Id;
        Assert.All(Load(db, type, ignoreFilters: []), row => Assert.Equal(theirs.Id, row.AccountId));
    }

    [Theory]
    [MemberData(nameof(AccountOwnedTypes))]
    public void Every_account_owned_entity_returns_nothing_without_an_account(string typeName)
    {
        var type = DomainType(typeName);
        var account = Account.Create("Someone");
        var parent = Company.Create(account.Id, "Parent");
        TestDb.Seed(account, parent);
        TestDb.Seed(Samples[type](account.Id, parent));

        using var db = TestDb.CreateContext(accountId: null);

        Assert.Empty(Load(db, type, ignoreFilters: []));
    }

    [Theory]
    [MemberData(nameof(SoftDeletableTypes))]
    public void Every_soft_deletable_entity_hides_deleted_rows(string typeName)
    {
        var type = DomainType(typeName);
        var account = Account.Create("Owner");
        var parent = Company.Create(account.Id, "Parent");
        TestDb.Seed(account, parent);
        var kept = (BaseEntity)Samples[type](account.Id, parent);
        var deleted = (BaseEntity)Samples[type](account.Id, parent);
        TestDb.Seed(kept, deleted);

        // Delete through EF: the interceptor turns it into a soft delete.
        using (var writer = TestDb.CreateContext(account.Id))
        {
            writer.Remove(writer.Find(type, deleted.Id)!);
            writer.SaveChanges();
        }

        using var db = TestDb.CreateContext(account.Id);

        var visibleIds = Load(db, type, ignoreFilters: []).Select(r => ((BaseEntity)r).Id).ToList();
        Assert.Contains(kept.Id, visibleIds);
        Assert.DoesNotContain(deleted.Id, visibleIds);

        var withDeleted = Load(db, type, ignoreFilters: [QueryFilterNames.SoftDelete]).Cast<ISoftDeletable>().ToList();
        var row = Assert.Single(withDeleted, r => ((BaseEntity)r).Id == deleted.Id);
        Assert.True(row.IsDeleted);
        Assert.NotNull(row.DeletedUtc);
    }

    // Both belong to a user, who must exist.
    private static AppUser SampleUser(Guid accountId)
    {
        var user = AppUser.Create(accountId, $"{Guid.NewGuid():N}@example.test", "Sample", At);
        TestDb.Seed(user);
        return user;
    }

    private static Mailbox SampleMailbox(Guid accountId)
    {
        var user = SampleUser(accountId);
        var mailbox = Mailbox.Create(accountId, user.Id);
        mailbox.Update("Sample", "me@example.test", "me", "mail.example.test", 465, null, null, true, 20);
        return mailbox;
    }

    private static MailPosition SamplePosition(Guid accountId)
    {
        var mailbox = SampleMailbox(accountId);
        TestDb.Seed(mailbox);
        return MailPosition.Create(accountId, mailbox.Id, MailFolderKind.Inbox, 1, At);
    }

    private static ReceivedEmail SampleReceived(Guid accountId, Company parent)
    {
        var received = ReceivedEmail.Create(
            accountId, SampleMailbox(accountId).UserId, $"{Guid.NewGuid():N}@x.example", MailKind.Reply, At, "Sample", "s@x.example", "Hi", null, MailText.Empty);
        received.BelongsTo(parent.Id, null);
        return received;
    }

    private static List<Type> DomainTypes<TInterface>() =>
        typeof(BaseEntity).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(TInterface).IsAssignableFrom(t))
            .OrderBy(t => t.Name)
            .ToList();

    private static Type DomainType(string name) => typeof(BaseEntity).Assembly.GetTypes().Single(t => t.FullName == name);

    private static TheoryData<string> Names(IEnumerable<Type> types)
    {
        var data = new TheoryData<string>();
        foreach (var type in types)
        {
            data.Add(type.FullName!);
        }

        return data;
    }

    private static readonly MethodInfo LoadMethod =
        typeof(QueryFilterCoverageTests).GetMethod(nameof(LoadTyped), BindingFlags.NonPublic | BindingFlags.Static)!;

    private static List<IAccountOwned> Load(AppDbContext db, Type type, string[] ignoreFilters) =>
        (List<IAccountOwned>)LoadMethod.MakeGenericMethod(type).Invoke(null, [db, ignoreFilters])!;

    private static List<IAccountOwned> LoadTyped<T>(AppDbContext db, string[] ignoreFilters)
        where T : class, IAccountOwned
    {
        IQueryable<T> query = db.Set<T>().AsNoTracking();
        if (ignoreFilters.Length > 0)
        {
            // Test-only: lifts the named filter(s) to prove the hidden rows exist.
            query = query.IgnoreQueryFilters(ignoreFilters);
        }

        return query.AsEnumerable().Cast<IAccountOwned>().ToList();
    }
}

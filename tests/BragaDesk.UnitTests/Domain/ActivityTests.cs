using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;

namespace BragaDesk.UnitTests.Domain;

public sealed class ActivityTests
{
    private static readonly Guid AccountId = Guid.CreateVersion7();
    private static readonly Guid CompanyId = Guid.CreateVersion7();
    private static readonly DateTime At = new(2026, 12, 16, 14, 30, 0, DateTimeKind.Utc);

    [Fact]
    public void Create_sets_fields()
    {
        var personId = Guid.CreateVersion7();
        var dealId = Guid.CreateVersion7();

        var activity = Activity.Create(
            AccountId, ActivityType.Call, ActivityDirection.Outbound, At, "  Talked to Mike, wants a quote by Friday ",
            CompanyId, personId, dealId);

        Assert.Equal(AccountId, activity.AccountId);
        Assert.Equal(ActivityType.Call, activity.Type);
        Assert.Equal(ActivityDirection.Outbound, activity.Direction);
        Assert.Equal(At, activity.OccurredUtc);
        Assert.Equal("Talked to Mike, wants a quote by Friday", activity.Summary);
        Assert.Equal((CompanyId, personId, dealId), (activity.CompanyId, activity.PersonId, activity.DealId));
        Assert.False(activity.IsDeleted);
    }

    [Fact]
    public void Create_needs_at_least_one_link()
    {
        Assert.Throws<DomainException>(() =>
            Activity.Create(AccountId, ActivityType.Note, ActivityDirection.Internal, At, "x"));

        Assert.NotNull(Activity.Create(AccountId, ActivityType.Note, ActivityDirection.Internal, At, "x", companyId: CompanyId));
        Assert.NotNull(Activity.Create(AccountId, ActivityType.Note, ActivityDirection.Internal, At, "x", personId: Guid.CreateVersion7()));
        Assert.NotNull(Activity.Create(AccountId, ActivityType.Note, ActivityDirection.Internal, At, "x", dealId: Guid.CreateVersion7()));
    }

    [Fact]
    public void Create_guards_summary_account_time_and_ids()
    {
        Assert.Throws<DomainException>(() => Activity.Create(AccountId, ActivityType.Call, ActivityDirection.Outbound, At, " ", CompanyId));
        Assert.Throws<DomainException>(() => Activity.Create(
            AccountId, ActivityType.Call, ActivityDirection.Outbound, At, new string('a', Activity.SummaryMaxLength + 1), CompanyId));
        Assert.Throws<DomainException>(() => Activity.Create(Guid.Empty, ActivityType.Call, ActivityDirection.Outbound, At, "x", CompanyId));
        Assert.Throws<DomainException>(() => Activity.Create(
            AccountId, ActivityType.Call, ActivityDirection.Outbound, DateTime.SpecifyKind(At, DateTimeKind.Unspecified), "x", CompanyId));
        Assert.Throws<DomainException>(() => Activity.Create(AccountId, ActivityType.Call, ActivityDirection.Outbound, At, "x", Guid.Empty));
        Assert.Throws<DomainException>(() => Activity.Create(AccountId, (ActivityType)0, ActivityDirection.Outbound, At, "x", CompanyId));
        Assert.Throws<DomainException>(() => Activity.Create(AccountId, ActivityType.Call, (ActivityDirection)0, At, "x", CompanyId));
    }

    [Fact]
    public void Summary_at_the_maximum_length_is_accepted()
    {
        var summary = new string('a', Activity.SummaryMaxLength);

        Assert.Equal(summary, Activity.Create(AccountId, ActivityType.Note, ActivityDirection.Internal, At, summary, CompanyId).Summary);
    }

    [Theory]
    [InlineData(ActivityType.Note, ActivityDirection.Internal, true)]
    [InlineData(ActivityType.Note, ActivityDirection.Outbound, false)]
    [InlineData(ActivityType.Note, ActivityDirection.Inbound, false)]
    [InlineData(ActivityType.Call, ActivityDirection.Outbound, true)]
    [InlineData(ActivityType.Email, ActivityDirection.Inbound, true)]
    [InlineData(ActivityType.Meeting, ActivityDirection.Outbound, true)]
    [InlineData(ActivityType.LinkedInMessage, ActivityDirection.Inbound, true)]
    [InlineData(ActivityType.Call, ActivityDirection.Internal, false)]
    [InlineData(ActivityType.Email, ActivityDirection.Internal, false)]
    public void Notes_are_internal_and_contacts_have_a_direction(ActivityType type, ActivityDirection direction, bool allowed)
    {
        Activity Create() => Activity.Create(AccountId, type, direction, At, "x", CompanyId);

        if (allowed)
        {
            Assert.Equal(direction, Create().Direction);
        }
        else
        {
            Assert.Throws<DomainException>(Create);
        }
    }

    [Fact]
    public void Is_append_only_no_public_setters_and_no_edit_methods()
    {
        var type = typeof(Activity);

        Assert.All(type.GetProperties(), p => Assert.False(p.SetMethod?.IsPublic ?? false, $"{p.Name} has a public setter"));

        var publicMethods = type.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance)
            .Where(m => !m.IsSpecialName && m.DeclaringType != typeof(object))
            .Select(m => m.Name)
            .ToHashSet();

        // What reading replies finds out later: the email came back, or who the unknown writer is. And "No reply needed", which is about
        // Today only. What was logged stays as it is.
        Assert.Equal(["AttachPerson", "MarkAsNoContact", "MarkDeleted", "SayNoReplyNeeded", "TakeBackNoReplyNeeded"], publicMethods.Order());
    }

    [Fact]
    public void Can_only_be_soft_deleted()
    {
        var activity = Activity.Create(AccountId, ActivityType.Note, ActivityDirection.Internal, At, "x", CompanyId);

        activity.MarkDeleted(At.AddHours(1));

        Assert.True(activity.IsDeleted);
        Assert.Equal(At.AddHours(1), activity.DeletedUtc);
        Assert.Equal("x", activity.Summary);
    }
}

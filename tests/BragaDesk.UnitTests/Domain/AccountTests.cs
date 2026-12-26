using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;

namespace BragaDesk.UnitTests.Domain;

public sealed class AccountTests
{
    [Fact]
    public void Create_starts_with_customer_management_only()
    {
        var account = Account.Create("Rivera Sign Shop");

        Assert.True(account.HasModule(AccountModules.CustomerManagement));
        Assert.False(account.HasModule(AccountModules.SupplierManagement));
    }

    [Fact]
    public void HasModule_is_false_for_None()
    {
        Assert.False(Account.Create("Rivera Sign Shop").HasModule(AccountModules.None));
    }

    [Fact]
    public void Create_rejects_a_blank_name()
    {
        Assert.Throws<DomainException>(() => Account.Create(" "));
    }

    [Fact]
    public void Create_uses_the_account_defaults()
    {
        var account = Account.Create("Rivera Sign Shop");

        Assert.Equal("America/New_York", account.TimeZoneId);
        Assert.Equal(7, account.FollowUpCadenceDays);
        Assert.Equal(3, account.FollowUpMaxAttempts);
        Assert.Equal(14, account.StaleDealDays);
        Assert.Equal(AccountDefaults.TimeZoneId, account.TimeZoneId);
        Assert.Equal(AccountDefaults.FollowUpCadenceDays, account.FollowUpCadenceDays);
        Assert.Equal(AccountDefaults.FollowUpMaxAttempts, account.FollowUpMaxAttempts);
        Assert.Equal(AccountDefaults.StaleDealDays, account.StaleDealDays);
    }

    [Fact]
    public void Defaults_lie_inside_their_allowed_ranges()
    {
        Assert.InRange(AccountDefaults.FollowUpCadenceDays, AccountDefaults.FollowUpCadenceDaysMin, AccountDefaults.FollowUpCadenceDaysMax);
        Assert.InRange(AccountDefaults.FollowUpMaxAttempts, AccountDefaults.FollowUpMaxAttemptsMin, AccountDefaults.FollowUpMaxAttemptsMax);
        Assert.InRange(AccountDefaults.StaleDealDays, AccountDefaults.StaleDealDaysMin, AccountDefaults.StaleDealDaysMax);
    }

    [Fact]
    public void UpdateSettings_applies_valid_values()
    {
        var account = Account.Create("Rivera Sign Shop");

        account.UpdateSettings("America/Chicago", 10, 5, 30);

        Assert.Equal("America/Chicago", account.TimeZoneId);
        Assert.Equal(10, account.FollowUpCadenceDays);
        Assert.Equal(5, account.FollowUpMaxAttempts);
        Assert.Equal(30, account.StaleDealDays);
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(90, 10, 180)]
    public void UpdateSettings_accepts_the_range_bounds(int cadence, int attempts, int stale)
    {
        var account = Account.Create("Rivera Sign Shop");

        account.UpdateSettings("America/New_York", cadence, attempts, stale);

        Assert.Equal((cadence, attempts, stale), (account.FollowUpCadenceDays, account.FollowUpMaxAttempts, account.StaleDealDays));
    }

    [Theory]
    [InlineData(0, 3, 14, "FollowUpCadenceDays")]
    [InlineData(91, 3, 14, "FollowUpCadenceDays")]
    [InlineData(7, 0, 14, "FollowUpMaxAttempts")]
    [InlineData(7, 11, 14, "FollowUpMaxAttempts")]
    [InlineData(7, 3, 0, "StaleDealDays")]
    [InlineData(7, 3, 181, "StaleDealDays")]
    public void UpdateSettings_rejects_out_of_range_values_and_changes_nothing(int cadence, int attempts, int stale, string field)
    {
        var account = Account.Create("Rivera Sign Shop");

        var ex = Assert.Throws<DomainException>(() => account.UpdateSettings("America/Chicago", cadence, attempts, stale));

        Assert.Contains(field, ex.Message);
        Assert.Equal(AccountDefaults.TimeZoneId, account.TimeZoneId);
        Assert.Equal(AccountDefaults.FollowUpCadenceDays, account.FollowUpCadenceDays);
        Assert.Equal(AccountDefaults.FollowUpMaxAttempts, account.FollowUpMaxAttempts);
        Assert.Equal(AccountDefaults.StaleDealDays, account.StaleDealDays);
    }

    [Theory]
    [InlineData("")]
    [InlineData("Mars/Olympus_Mons")]
    [InlineData("Eastern Standard Time")] // a Windows id, not IANA
    public void UpdateSettings_rejects_a_time_zone_that_is_not_iana(string zone)
    {
        var account = Account.Create("Rivera Sign Shop");

        Assert.Throws<DomainException>(() => account.UpdateSettings(zone, 7, 3, 14));
        Assert.Equal(AccountDefaults.TimeZoneId, account.TimeZoneId);
    }
}

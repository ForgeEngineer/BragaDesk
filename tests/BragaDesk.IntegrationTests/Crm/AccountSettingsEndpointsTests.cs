using System.Net;
using BragaDesk.Application.Features.AccountSettings;
using BragaDesk.Domain.Common;
using BragaDesk.Infrastructure.Identity;
using BragaDesk.IntegrationTests.Auth;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Crm;

public sealed class AccountSettingsEndpointsTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    private const string Url = "/api/v1/account/settings";

    [Fact]
    public async Task Get_returns_defaults_and_the_ranges_from_AccountDefaults()
    {
        var owner = await CrmApi.SignUpAsync(factory);

        var settings = await owner.GetAsync<AccountSettingsDto>(Url);

        Assert.Equal(AccountDefaults.TimeZoneId, settings.TimeZoneId);
        Assert.Equal(AccountDefaults.FollowUpCadenceDays, settings.FollowUpCadenceDays);
        Assert.Equal(AccountDefaults.FollowUpMaxAttempts, settings.FollowUpMaxAttempts);
        Assert.Equal(AccountDefaults.StaleDealDays, settings.StaleDealDays);
        Assert.Equivalent(AccountSettingLimits.Current, settings.Limits, strict: true);
    }

    [Fact]
    public async Task Owner_can_update_and_a_member_gets_403_with_nothing_changed()
    {
        var owner = await CrmApi.SignUpAsync(factory);
        var member = await AddMemberAsync(owner.AccountId);

        var updated = await owner.SendOkAsync<AccountSettingsDto>(HttpMethod.Put, Url, new
        {
            timeZoneId = "America/Chicago", followUpCadenceDays = 10, followUpMaxAttempts = 5, staleDealDays = 30,
        });
        Assert.Equal("America/Chicago", updated.TimeZoneId);
        Assert.Equal(10, updated.FollowUpCadenceDays);

        var memberRead = await member.GetAsync<AccountSettingsDto>(Url);
        Assert.Equal("America/Chicago", memberRead.TimeZoneId);

        var refused = await member.SendAsync(HttpMethod.Put, Url, new
        {
            timeZoneId = "Europe/London", followUpCadenceDays = 1, followUpMaxAttempts = 1, staleDealDays = 1,
        });
        await ProblemAsync(refused, HttpStatusCode.Forbidden, "owner_only");

        var after = await owner.GetAsync<AccountSettingsDto>(Url);
        Assert.Equivalent(updated, after, strict: true);
    }

    [Fact]
    public async Task The_account_name_can_be_changed_and_stays_when_left_out()
    {
        var owner = await CrmApi.SignUpAsync(factory, "Before");
        var bystander = await CrmApi.SignUpAsync(factory, "Bystander");
        Task<HttpResponseMessage> PutAsync(string? accountName) => owner.SendAsync(HttpMethod.Put, Url, new
        {
            accountName, timeZoneId = "America/New_York", followUpCadenceDays = 7, followUpMaxAttempts = 3, staleDealDays = 14,
        });

        await owner.Http.ExpectAsync(await PutAsync("  After "), HttpStatusCode.OK);
        await owner.Http.ExpectAsync(await PutAsync(null), HttpStatusCode.OK);
        Assert.Equal("After", (await owner.GetAsync<AccountSettingsDto>(Url)).AccountName);
        Assert.Equal("Bystander", (await bystander.GetAsync<AccountSettingsDto>(Url)).AccountName);

        foreach (var bad in new[] { "  ", new string('x', 201) })
        {
            var problem = await ProblemAsync(await PutAsync(bad), HttpStatusCode.UnprocessableEntity, "validation_failed");
            Assert.True(problem.GetProperty("errors").TryGetProperty("accountName", out _));
        }

        Assert.Equal("After", (await owner.GetAsync<AccountSettingsDto>(Url)).AccountName);
    }

    [Theory]
    [InlineData("Eastern Standard Time", 7, 3, 14, "timeZoneId")]
    [InlineData("Not/AZone", 7, 3, 14, "timeZoneId")]
    [InlineData("", 7, 3, 14, "timeZoneId")]
    [InlineData("America/New_York", 0, 3, 14, "followUpCadenceDays")]
    [InlineData("America/New_York", 91, 3, 14, "followUpCadenceDays")]
    [InlineData("America/New_York", 7, 11, 14, "followUpMaxAttempts")]
    [InlineData("America/New_York", 7, 3, 181, "staleDealDays")]
    public async Task Out_of_range_or_unknown_values_return_422(string zone, int cadence, int attempts, int stale, string field)
    {
        var owner = await CrmApi.SignUpAsync(factory);

        var response = await owner.SendAsync(HttpMethod.Put, Url, new
        {
            timeZoneId = zone, followUpCadenceDays = cadence, followUpMaxAttempts = attempts, staleDealDays = stale,
        });

        var problem = await ProblemAsync(response, HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _), problem.ToString());
    }

    // Invites are deferred (CLAUDE.md §1.9), so the Member is created through UserManager and then signs in over HTTP.
    private async Task<CrmApi> AddMemberAsync(Guid accountId)
    {
        var email = AuthHttp.NewEmail();
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
            var user = AppUser.Create(accountId, email, "Member", DateTime.UtcNow);
            Assert.True((await users.CreateAsync(user, AuthHttp.StrongPassword)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, UserRoles.Member)).Succeeded);
        }

        var login = await AuthHttp.LoginAsync(factory.CreateBareClient(), email);
        login.EnsureSuccessStatusCode();
        return CrmApi.ForToken(factory, await AuthHttp.AccessTokenAsync(login), accountId);
    }
}

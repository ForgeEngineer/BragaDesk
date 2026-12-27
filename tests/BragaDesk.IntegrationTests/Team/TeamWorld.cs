using System.Text.Json;
using BragaDesk.Application.Features.AccountSettings;
using BragaDesk.Application.Features.Email;
using BragaDesk.Application.Features.People;
using BragaDesk.Application.Features.Team;
using BragaDesk.Domain.Common;
using BragaDesk.IntegrationTests.Auth;
using BragaDesk.IntegrationTests.Crm;
using BragaDesk.IntegrationTests.Email;

namespace BragaDesk.IntegrationTests.Team;

/// <summary>A user of an account, signed in.</summary>
internal sealed record Member(CrmApi Api, Guid Id, string Name)
{
    public string Email { get; init; } = string.Empty;

    public string RefreshToken { get; init; } = string.Empty;
}

/// <summary>Sam signed up and is the manager; Ana was invited by Sam and joined with the link.</summary>
internal static class TeamWorld
{
    public static async Task<Member> SamAsync(BragaDeskApiFactory factory, string account = "Rivera Co")
    {
        var api = await CrmApi.SignUpAsync(factory, account);
        var me = await api.SendOkAsync<JsonElement>(HttpMethod.Put, "/api/v1/auth/me", new { name = "Sam" });
        return new Member(api, me.GetProperty("userId").GetGuid(), "Sam");
    }

    public static async Task<(Member Sam, Member Ana)> TeamAsync(BragaDeskApiFactory factory)
    {
        var sam = await SamAsync(factory);
        return (sam, await JoinAsync(factory, sam, "Ana"));
    }

    public static async Task<Member> JoinAsync(BragaDeskApiFactory factory, Member first, string name, string role = UserRoles.Member)
    {
        var email = AuthHttp.NewEmail();
        var invite = await first.Api.SendOkAsync<InviteLinkDto>(HttpMethod.Post, "/api/v1/team/invites", new { email, role });
        var joined = await factory.CreateBareClient().PostAsJsonAsync("/api/v1/auth/invite/accept", new { token = invite.Token, name, password = AuthHttp.StrongPassword });
        joined.EnsureSuccessStatusCode();
        var api = CrmApi.ForToken(factory, await AuthHttp.AccessTokenAsync(joined), first.Api.AccountId);
        var me = await api.GetAsync<JsonElement>("/api/v1/auth/me");
        return new Member(api, me.GetProperty("userId").GetGuid(), name) { Email = email, RefreshToken = AuthHttp.RefreshTokenFrom(joined)! };
    }

    /// <summary>The address under every email, and a mailbox on this computer for each of them.</summary>
    public static async Task WithMailboxesAsync(MailLab lab, params Member[] members)
    {
        await members[0].Api.SendOkAsync<AccountSettingsDto>(HttpMethod.Put, "/api/v1/account/settings", new
        {
            timeZoneId = "America/New_York", followUpCadenceDays = 7, followUpMaxAttempts = 3, staleDealDays = 14, postalAddress = "1 Main St\nMapleton, NC 28000",
        });
        foreach (var member in members)
        {
            await member.Api.SendOkAsync<MailboxDto>(HttpMethod.Put, "/api/v1/mailbox", new
            {
                fromName = member.Name, emailAddress = $"{member.Name.ToLowerInvariant()}@rivera.example", username = MailUser(member), password = MailLab.Password,
                smtpHost = "localhost", smtpPort = lab.SmtpPort, imapHost = "localhost", imapPort = lab.ImapPort, saveCopy = false, dailyLimit = 50,
            });
        }
    }

    public static string MailUser(Member member) => $"{member.Name}-{member.Id:N}";

    public static async Task<PersonDto> OdetteAsync(CrmApi api, string company = "Cobblewick")
    {
        var to = await api.CreateCompanyAsync($"{company} {Guid.NewGuid():N}");
        return await api.CreatePersonAsync("Odette Fenwick", to.Id, new { email = $"to-{Guid.NewGuid():N}@x.example" });
    }

    public static Task<HttpResponseMessage> PostEmailAsync(CrmApi api, PersonDto to, string? seenContact = null, object? extra = null)
    {
        var body = new Dictionary<string, object?>
        {
            ["key"] = Guid.NewGuid(), ["companyId"] = to.CompanyId, ["personId"] = to.Id, ["to"] = to.Email, ["subject"] = "Hello", ["body"] = "Hi there!",
            ["seenContact"] = seenContact,
        };
        foreach (var property in extra?.GetType().GetProperties() ?? [])
        {
            body[property.Name] = property.GetValue(extra);
        }

        return api.Http.PostAsJsonAsync("/api/v1/emails", body);
    }
}

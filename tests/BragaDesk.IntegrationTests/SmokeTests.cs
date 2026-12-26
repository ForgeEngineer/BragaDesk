using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Deals;
using BragaDesk.Application.Features.Import;
using BragaDesk.Application.Features.Tasks;
using BragaDesk.Domain.Enums;
using BragaDesk.IntegrationTests.Crm;
using BragaDesk.IntegrationTests.Import;
using static BragaDesk.IntegrationTests.Auth.AuthHttp;

namespace BragaDesk.IntegrationTests;

/// <summary>
/// The manual BragaDesk.API.http walk-through, automated: one user's day end to end over real HTTP on PostgreSQL
/// (real auth, real cookies with the CSRF header and Origin, real migrations).
/// </summary>
public sealed class SmokeTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    [Fact]
    public async Task Full_walk_through_from_register_to_logout()
    {
        var client = factory.CreateBareClient();
        var email = $"smoke-{Guid.NewGuid():N}@test.local";

        // Register → me
        var register = await RegisterAsync(client, email, name: "Smoke Owner", accountName: "Smoke Co");
        await client.ExpectAsync(register, HttpStatusCode.OK);
        var accessToken = await AccessTokenAsync(register);
        client.WithBearer(accessToken);
        Assert.NotNull(RefreshTokenFrom(register));

        var me = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        Assert.Equal(email, me.GetProperty("email").GetString());
        Assert.Equal("Smoke Co", me.GetProperty("accountName").GetString());
        var api = CrmApi.ForToken(factory, accessToken, me.GetProperty("accountId").GetGuid());

        // Company → person in it → deal with a value
        var company = await api.CreateCompanyAsync("Acme Roofing", new { website = "acme.example", city = "Mapleton" });
        var person = await api.CreatePersonAsync("Mike Jones", company.Id, new { email = "mike@acme.example" });
        Assert.Equal("Acme Roofing", person.CompanyName);

        var deal = await api.CreateDealAsync("Roof repair", company.Id, person.Id, new { value = 4250.50m, expiresOn = new DateOnly(2027, 1, 15) });
        Assert.Equal(4250.50m, deal.Value);
        Assert.Equal(("Acme Roofing", "Mike Jones"), (deal.CompanyName, deal.PersonName));

        // Outbound call → follow-up task
        var call = await api.LogAsync(ActivityType.Call, ActivityDirection.Outbound, "Talked to Mike, wants a quote by Friday",
            personId: person.Id, dealId: deal.Id);
        var task = await api.CreateTaskAsync("Send Mike the quote", new DateOnly(2027, 1, 8), personId: person.Id, dealId: deal.Id);
        Assert.False(task.IsCompleted);

        // The company's timeline shows the call (linked through the person and the deal, not the company itself).
        var timeline = await api.GetAsync<PagedResult<ActivityDto>>($"/api/v1/companies/{company.Id}/timeline");
        var shown = Assert.Single(timeline.Items);
        Assert.Equal((call.Id, "Talked to Mike, wants a quote by Friday"), (shown.Id, shown.Summary));

        // Complete the task → mark the deal won
        var done = await api.SendOkAsync<TaskDto>(HttpMethod.Post, $"/api/v1/tasks/{task.Id}/complete");
        Assert.True(done.IsCompleted);
        Assert.NotNull(done.CompletedUtc);

        var won = await api.SendOkAsync<DealDto>(HttpMethod.Post, $"/api/v1/deals/{deal.Id}/won");
        Assert.Equal(DealStage.Won, won.Stage);
        Assert.False(won.IsOpen);
        Assert.NotNull(won.WonUtc);
        Assert.Equal(won, await api.GetAsync<DealDto>($"/api/v1/deals/{deal.Id}"));

        // Login again → refresh (CSRF header + Origin) → logout
        var login = await LoginAsync(client, email);
        await client.ExpectAsync(login, HttpStatusCode.OK);
        var loginRefresh = RefreshTokenFrom(login)!;

        var refreshed = await RefreshAsync(client, loginRefresh, csrfHeader: true, origin: BragaDeskApiFactory.ClientOrigin);
        await client.ExpectAsync(refreshed, HttpStatusCode.OK);
        var rotated = RefreshTokenFrom(refreshed)!;
        Assert.NotEqual(loginRefresh, rotated);

        var fresh = factory.CreateBareClient().WithBearer(await AccessTokenAsync(refreshed));
        var deals = await fresh.GetFromJsonAsync<PagedResult<DealDto>>("/api/v1/deals");
        Assert.Equal([deal.Id], deals!.Items.Select(d => d.Id));

        var logout = await LogoutAsync(client, rotated);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, rotated)).StatusCode);
    }

    [Fact]
    public async Task Import_then_first_contact_then_reply()
    {
        var api = await CrmApi.SignUpAsync(factory);

        // Preview → confirm a sample file
        var report = await api.ImportAsync(ImportFiles.Seed("maple-county-prospects.xlsx"), "maple county");
        Assert.Equal(new ImportTotals(6, 8, 0, 0), report.Totals);

        // Nobody has been contacted yet: the import's own notes don't count.
        var never = await ViewAsync(api, "neverContacted");
        Assert.Equal(6, never.Count);
        var bakery = never.Single(c => c.Name == "Copper Finch Bakery");
        Assert.Equal("Rod (Rodrick) Pennywhistle", bakery.PrimaryContact?.Name);

        // Outbound call → waiting on reply
        await api.LogAsync(ActivityType.Call, ActivityDirection.Outbound, "Left a voicemail", companyId: bakery.Id, occurredUtc: DateTime.UtcNow.AddHours(-1));
        Assert.DoesNotContain(await ViewAsync(api, "neverContacted"), c => c.Id == bakery.Id);
        Assert.Equal([bakery.Id], (await ViewAsync(api, "waitingOnReply")).Select(c => c.Id));

        // Inbound reply → no longer waiting, and not "never contacted" either
        await api.LogAsync(ActivityType.Email, ActivityDirection.Inbound, "Wants to talk on Monday", personId: bakery.PrimaryContact!.Id);
        Assert.Empty(await ViewAsync(api, "waitingOnReply"));
        Assert.Equal(5, (await ViewAsync(api, "neverContacted")).Count);
    }

    private static async Task<IReadOnlyList<CompanyDto>> ViewAsync(CrmApi api, string view) =>
        (await api.GetAsync<PagedResult<CompanyDto>>($"/api/v1/companies?view={view}&pageSize=100")).Items;
}

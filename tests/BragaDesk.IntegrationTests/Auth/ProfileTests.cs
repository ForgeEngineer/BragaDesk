using System.Net;
using System.Text.Json;
using BragaDesk.IntegrationTests.Crm;
using static BragaDesk.IntegrationTests.Auth.AuthHttp;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Auth;

/// <summary>PUT /auth/me and POST /auth/change-password.</summary>
public sealed class ProfileTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    private const string NewPassword = "Different-Passw0rd!";

    [Fact]
    public async Task Changing_my_name_changes_only_mine()
    {
        var other = factory.CreateBareClient();
        other.WithBearer((await RegisterNewAsync(other)).AccessToken);
        var client = factory.CreateBareClient();
        client.WithBearer((await RegisterNewAsync(client)).AccessToken);

        var changed = await client.PutAsJsonAsync("/api/v1/auth/me", new { name = "  New Name " });

        await client.ExpectAsync(changed, HttpStatusCode.OK);
        Assert.Equal("New Name", (await changed.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("name").GetString());
        Assert.Equal("New Name", (await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/me")).GetProperty("name").GetString());
        Assert.Equal("Test User", (await other.GetFromJsonAsync<JsonElement>("/api/v1/auth/me")).GetProperty("name").GetString());

        foreach (var bad in new[] { " ", new string('x', 201) })
        {
            await ProblemAsync(await client.PutAsJsonAsync("/api/v1/auth/me", new { name = bad }), HttpStatusCode.UnprocessableEntity, "validation_failed");
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateBareClient().PutAsJsonAsync("/api/v1/auth/me", new { name = "x" })).StatusCode);
    }

    [Fact]
    public async Task Changing_the_password_signs_out_the_others_and_keeps_this_session()
    {
        var client = factory.CreateBareClient();
        var mine = await RegisterNewAsync(client);
        var otherDevice = RefreshTokenFrom(await LoginAsync(client, mine.Email))!;
        client.WithBearer(mine.AccessToken);

        var response = await ChangeAsync(client, StrongPassword, NewPassword);
        await client.ExpectAsync(response, HttpStatusCode.OK);
        var newToken = RefreshTokenFrom(response)!;
        Assert.False(string.IsNullOrEmpty(await AccessTokenAsync(response)));

        // The other device wakes up and presents its old token. It is refused, and that must not end the new session.
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, otherDevice)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, mine.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(client, newToken)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client, mine.Email)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, mine.Email, NewPassword)).StatusCode);
    }

    [Fact]
    public async Task A_wrong_current_or_a_weak_new_password_changes_nothing_and_ends_no_session()
    {
        var client = factory.CreateBareClient();
        var session = await RegisterNewAsync(client);
        client.WithBearer(session.AccessToken);

        foreach (var (current, next, field) in new[]
                 {
                     ("Wrong-Passw0rd!!", NewPassword, "currentPassword"),
                     ("", NewPassword, "currentPassword"),
                     (StrongPassword, "short", "newPassword"),
                     (StrongPassword, StrongPassword, "newPassword"),
                     (StrongPassword, "", "newPassword"),
                 })
        {
            var problem = await ProblemAsync(await ChangeAsync(client, current, next), HttpStatusCode.UnprocessableEntity, "validation_failed");
            Assert.True(problem.GetProperty("errors").TryGetProperty(field, out _), problem.ToString());
        }

        Assert.Equal(HttpStatusCode.OK, (await LoginAsync(client, session.Email)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(client, session.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await ChangeAsync(factory.CreateBareClient(), StrongPassword, NewPassword)).StatusCode);
    }

    [Fact]
    public async Task Guessing_the_current_password_locks_like_sign_in()
    {
        var client = factory.CreateBareClient();
        var session = await RegisterNewAsync(client);
        client.WithBearer(session.AccessToken);
        for (var i = 0; i < 5; i++)
        {
            await ChangeAsync(client, "Wrong-Passw0rd!!", NewPassword);
        }

        await ProblemAsync(await ChangeAsync(client, StrongPassword, NewPassword), HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client, session.Email)).StatusCode);
    }

    [Fact]
    public async Task Changing_the_password_is_rate_limited()
    {
        using var limited = factory.WithWebHostBuilder(b => b.UseSetting("RateLimiting:CredentialsPermitLimit", "2"));
        var client = limited.CreateClient(new() { HandleCookies = false });
        client.WithBearer((await RegisterNewAsync(client)).AccessToken); // the first of the two

        await ChangeAsync(client, "Wrong-Passw0rd!!", NewPassword);
        var third = await ChangeAsync(client, "Wrong-Passw0rd!!", NewPassword);

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.True(third.Headers.RetryAfter?.Delta > TimeSpan.Zero);
    }

    [Fact]
    public async Task Replaying_a_signed_out_token_does_not_end_the_users_other_sessions()
    {
        var client = factory.CreateBareClient();
        var session = await RegisterNewAsync(client);
        var otherDevice = RefreshTokenFrom(await LoginAsync(client, session.Email))!;
        await LogoutAsync(client, session.RefreshToken);

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, session.RefreshToken)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(client, otherDevice)).StatusCode);
    }

    private static Task<HttpResponseMessage> ChangeAsync(HttpClient client, string currentPassword, string newPassword) =>
        client.PostAsJsonAsync("/api/v1/auth/change-password", new { currentPassword, newPassword });
}

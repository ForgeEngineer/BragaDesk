using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BragaDesk.API.Security;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Identity;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.Net.Http.Headers;
using static BragaDesk.IntegrationTests.Auth.AuthHttp;

namespace BragaDesk.IntegrationTests.Auth;

/// <summary>Register, login, refresh, logout and me, through real HTTP with the real Identity stores on PostgreSQL.</summary>
public sealed class AuthEndpointTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    [Fact]
    public async Task Register_then_me_then_companies_works_with_the_issued_token()
    {
        var client = factory.CreateBareClient();
        var email = NewEmail();

        var register = await RegisterAsync(client, email, name: "Sam B", accountName: "Rivera Sign Shop");
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);
        var accessToken = await AccessTokenAsync(register);

        var me = await client.WithBearer(accessToken).GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        Assert.Equal(email, me.GetProperty("email").GetString());
        Assert.Equal("Sam B", me.GetProperty("name").GetString());
        Assert.Equal("Rivera Sign Shop", me.GetProperty("accountName").GetString());
        Assert.Equal(UserRoles.Owner, me.GetProperty("role").GetString());
        Assert.Equal((int)AccountModules.CustomerManagement, me.GetProperty("modules").GetInt32());

        var accountId = me.GetProperty("accountId").GetGuid();
        var account = await factory.QueryDbAsync(db => db.Accounts.SingleAsync(a => a.Id == accountId));
        Assert.Equal(AccountDefaults.TimeZoneId, account.TimeZoneId);
        Assert.Equal(AccountDefaults.FollowUpCadenceDays, account.FollowUpCadenceDays);

        await factory.SeedAsync(Company.Create(accountId, "First Customer"));
        var page = await client.GetFromJsonAsync<PagedResult<CompanyDto>>("/api/v1/companies");
        Assert.Equal(["First Customer"], page!.Items.Select(c => c.Name));
    }

    [Fact]
    public async Task Access_token_carries_the_expected_claims_and_lives_15_minutes()
    {
        var client = factory.CreateBareClient();
        var session = await RegisterNewAsync(client);

        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(session.AccessToken);

        Assert.True(Guid.TryParse(jwt.GetClaim(AppClaimTypes.UserId).Value, out _));
        Assert.Equal(session.Email, jwt.GetClaim(AppClaimTypes.Email).Value);
        Assert.True(Guid.TryParse(jwt.GetClaim(AppClaimTypes.AccountId).Value, out _));
        Assert.Equal(UserRoles.Owner, jwt.GetClaim(AppClaimTypes.Role).Value);
        Assert.InRange(jwt.ValidTo - jwt.IssuedAt, TimeSpan.FromMinutes(14.9), TimeSpan.FromMinutes(15.1));
    }

    [Fact]
    public async Task The_refresh_token_is_never_in_the_body_and_is_stored_only_as_a_hash()
    {
        var client = factory.CreateBareClient();
        var response = await RegisterAsync(client, NewEmail());
        var refreshToken = RefreshTokenFrom(response)!;

        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(refreshToken, body);

        // Only this user's tokens: the run database is shared with every other test.
        var userId = Guid.Parse(new JsonWebTokenHandler().ReadJsonWebToken(await AccessTokenAsync(response)).GetClaim(AppClaimTypes.UserId).Value);
        var stored = await factory.QueryDbAsync(db => db.RefreshTokens.Where(t => t.UserId == userId).Select(t => t.TokenHash).ToListAsync());
        Assert.Single(stored);
        Assert.DoesNotContain(refreshToken, stored);
        Assert.Contains(RefreshTokenHasher.Hash(refreshToken), stored);
    }

    [Fact]
    public async Task Refresh_cookie_is_HttpOnly_Secure_SameSite_Strict_and_scoped_to_the_auth_path()
    {
        var response = await RegisterAsync(factory.CreateBareClient(), NewEmail());

        var cookie = RefreshSetCookie(response)!;

        Assert.True(cookie.HttpOnly);
        Assert.True(cookie.Secure);
        Assert.Equal(SameSiteMode.Strict, cookie.SameSite);
        Assert.Equal("/api/v1/auth", cookie.Path.Value);
        Assert.InRange(cookie.Expires!.Value - DateTimeOffset.UtcNow, TimeSpan.FromDays(13.9), TimeSpan.FromDays(14.1));
    }

    [Fact]
    public async Task Login_succeeds_with_the_right_password_whatever_the_email_case()
    {
        var client = factory.CreateBareClient();
        var session = await RegisterNewAsync(client);

        var response = await LoginAsync(client, session.Email.ToUpperInvariant());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(RefreshTokenFrom(response));
    }

    [Fact]
    public async Task Wrong_password_and_unknown_email_give_the_same_401()
    {
        var client = factory.CreateBareClient();
        var session = await RegisterNewAsync(client);

        var wrongPassword = await LoginAsync(client, session.Email, "Wrong-Passw0rd!!");
        var unknownEmail = await LoginAsync(client, NewEmail(), "Wrong-Passw0rd!!");

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);
        var a = await wrongPassword.Content.ReadFromJsonAsync<JsonElement>();
        var b = await unknownEmail.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("auth.invalid_credentials", a.GetProperty("code").GetString());
        Assert.Equal(a.GetProperty("code").GetString(), b.GetProperty("code").GetString());
        Assert.Equal(a.GetProperty("detail").GetString(), b.GetProperty("detail").GetString());
        Assert.Null(RefreshSetCookie(wrongPassword));
    }

    [Fact]
    public async Task Repeated_failures_lock_the_user_out_even_with_the_right_password()
    {
        var client = factory.CreateBareClient();
        var session = await RegisterNewAsync(client);

        for (var i = 0; i < IdentitySetup.MaxFailedAttempts; i++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await LoginAsync(client, session.Email, "Wrong-Passw0rd!!")).StatusCode);
        }

        var locked = await LoginAsync(client, session.Email);

        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);
        var problem = await locked.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("auth.invalid_credentials", problem.GetProperty("code").GetString());
        var lockoutEnd = await factory.QueryDbAsync(db =>
            db.Users.Where(u => u.Email == session.Email).Select(u => u.LockoutEnd).SingleAsync());
        Assert.True(lockoutEnd > DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Refresh_rotates_the_token_and_the_old_one_is_rejected_afterwards()
    {
        var client = factory.CreateBareClient();
        var session = await RegisterNewAsync(client);

        var refreshed = await RefreshAsync(client, session.RefreshToken);
        Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
        var newRefreshToken = RefreshTokenFrom(refreshed);
        Assert.NotNull(newRefreshToken);
        Assert.NotEqual(session.RefreshToken, newRefreshToken);

        var newAccessToken = await AccessTokenAsync(refreshed);
        var me = await factory.CreateBareClient().WithBearer(newAccessToken).GetAsync("/api/v1/auth/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);

        var replay = await RefreshAsync(client, session.RefreshToken);
        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        var problem = await replay.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("auth.invalid_refresh_token", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Presenting_a_revoked_token_revokes_every_token_of_that_user_only()
    {
        var client = factory.CreateBareClient();
        var victim = await RegisterNewAsync(client);
        var otherDevice = RefreshTokenFrom(await LoginAsync(client, victim.Email))!;
        var bystander = await RegisterNewAsync(client);

        var rotated = RefreshTokenFrom(await RefreshAsync(client, victim.RefreshToken))!;

        // The stolen, already-rotated token is replayed.
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, victim.RefreshToken)).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, rotated)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, otherDevice)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(client, bystander.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Refresh_without_a_cookie_is_401_and_clears_the_cookie()
    {
        var response = await RefreshAsync(factory.CreateBareClient(), refreshToken: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotNull(RefreshSetCookie(response));
        Assert.Null(RefreshTokenFrom(response));
    }

    [Theory]
    [InlineData(false, BragaDeskApiFactory.ClientOrigin)]
    [InlineData(true, "https://evil.example")]
    [InlineData(true, null)]
    public async Task Refresh_without_the_csrf_header_or_from_another_origin_is_rejected(bool csrfHeader, string? origin)
    {
        var client = factory.CreateBareClient();
        var session = await RegisterNewAsync(client);

        var response = await RefreshAsync(client, session.RefreshToken, csrfHeader, origin);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(RequireCsrfHeaderAttribute.ErrorCode, problem.GetProperty("code").GetString());

        // Refused before the handler ran: the token was not consumed.
        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(client, session.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Logout_revokes_the_refresh_token_and_clears_the_cookie()
    {
        var client = factory.CreateBareClient();
        var session = await RegisterNewAsync(client);

        var logout = await LogoutAsync(client, session.RefreshToken);

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        var cleared = RefreshSetCookie(logout)!;
        Assert.True(string.IsNullOrEmpty(cleared.Value.Value));
        Assert.True(cleared.Expires < DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(client, session.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Me_without_a_token_is_401()
    {
        var response = await factory.CreateBareClient().GetAsync("/api/v1/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Registering_an_email_twice_is_a_409()
    {
        var client = factory.CreateBareClient();
        var session = await RegisterNewAsync(client);

        var again = await RegisterAsync(client, session.Email.ToUpperInvariant());

        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        var problem = await again.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("auth.email_taken", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_weak_password_is_a_422_and_creates_no_account()
    {
        var accountName = $"Weak {Guid.NewGuid():N}";

        var response = await RegisterAsync(factory.CreateBareClient(), NewEmail(), password: "short", accountName: accountName);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("validation_failed", problem.GetProperty("code").GetString());
        Assert.True(problem.GetProperty("errors").TryGetProperty("password", out _));
        Assert.False(await factory.QueryDbAsync(db => db.Accounts.AnyAsync(a => a.Name == accountName)));
    }

    [Fact]
    public async Task Two_registrations_create_two_accounts_that_cannot_see_each_others_companies()
    {
        var a = await RegisterNewAsync(factory.CreateBareClient(), "Account A");
        var b = await RegisterNewAsync(factory.CreateBareClient(), "Account B");
        var accountA = await AccountIdAsync(a.AccessToken);
        var accountB = await AccountIdAsync(b.AccessToken);
        Assert.NotEqual(accountA, accountB);

        await factory.SeedAsync(Company.Create(accountA, "A's Customer"), Company.Create(accountB, "B's Customer"));

        Assert.Equal(["A's Customer"], await CompanyNamesAsync(a.AccessToken));
        Assert.Equal(["B's Customer"], await CompanyNamesAsync(b.AccessToken));
    }

    [Fact]
    public async Task Registration_disabled_returns_404_and_creates_nothing()
    {
        using var closed = factory.WithWebHostBuilder(b => b.UseSetting("Auth:AllowRegistration", "false"));
        var email = NewEmail();

        var response = await RegisterAsync(closed.CreateClient(new() { HandleCookies = false }), email);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.False(await factory.QueryDbAsync(db => db.Users.AnyAsync(u => u.Email == email)));
    }

    [Fact]
    public async Task Too_many_login_attempts_get_a_429_with_Retry_After()
    {
        using var limited = factory.WithWebHostBuilder(b => b.UseSetting("RateLimiting:CredentialsPermitLimit", "2"));
        var client = limited.CreateClient(new() { HandleCookies = false });

        await LoginAsync(client, NewEmail(), "Wrong-Passw0rd!!");
        await LoginAsync(client, NewEmail(), "Wrong-Passw0rd!!");
        var third = await LoginAsync(client, NewEmail(), "Wrong-Passw0rd!!");

        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.True(third.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        var problem = await third.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("rate_limited", problem.GetProperty("code").GetString());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("detail").GetString()));
    }

    [Fact]
    public async Task Cors_preflight_allows_the_client_origin_with_credentials()
    {
        var request = new HttpRequestMessage(HttpMethod.Options, "/api/v1/auth/refresh");
        request.Headers.Add(HeaderNames.Origin, BragaDeskApiFactory.ClientOrigin);
        request.Headers.Add(HeaderNames.AccessControlRequestMethod, "POST");
        request.Headers.Add(HeaderNames.AccessControlRequestHeaders, RequireCsrfHeaderAttribute.HeaderName);

        var response = await factory.CreateBareClient().SendAsync(request);

        Assert.Equal(BragaDeskApiFactory.ClientOrigin, response.Headers.GetValues(HeaderNames.AccessControlAllowOrigin).Single());
        Assert.Equal("true", response.Headers.GetValues(HeaderNames.AccessControlAllowCredentials).Single());
    }

    private async Task<Guid> AccountIdAsync(string accessToken)
    {
        var me = await factory.CreateBareClient().WithBearer(accessToken).GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        return me.GetProperty("accountId").GetGuid();
    }

    private async Task<List<string>> CompanyNamesAsync(string accessToken)
    {
        var page = await factory.CreateBareClient().WithBearer(accessToken)
            .GetFromJsonAsync<PagedResult<CompanyDto>>("/api/v1/companies");
        return page!.Items.Select(c => c.Name).ToList();
    }
}

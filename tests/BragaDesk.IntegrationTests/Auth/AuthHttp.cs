using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BragaDesk.API.Security;
using Microsoft.Net.Http.Headers;

namespace BragaDesk.IntegrationTests.Auth;

/// <summary>Calls the auth endpoints the way the PWA will, with explicit control over the refresh cookie.</summary>
internal static class AuthHttp
{
    public const string StrongPassword = "Corr3ct-Horse-Battery";

    public static string NewEmail() => $"user-{Guid.NewGuid():N}@example.test";

    public static Task<HttpResponseMessage> RegisterAsync(
        HttpClient client,
        string email,
        string password = StrongPassword,
        string name = "Test User",
        string accountName = "Test Co") =>
        client.PostAsJsonAsync("/api/v1/auth/register", new { email, password, name, accountName });

    public static Task<HttpResponseMessage> LoginAsync(HttpClient client, string email, string password = StrongPassword) =>
        client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });

    public static Task<HttpResponseMessage> RefreshAsync(
        HttpClient client,
        string? refreshToken,
        bool csrfHeader = true,
        string? origin = BragaDeskApiFactory.ClientOrigin) =>
        client.SendAsync(CookieRequest("/api/v1/auth/refresh", refreshToken, csrfHeader, origin));

    public static Task<HttpResponseMessage> LogoutAsync(HttpClient client, string? refreshToken) =>
        client.SendAsync(CookieRequest("/api/v1/auth/logout", refreshToken, csrfHeader: true, BragaDeskApiFactory.ClientOrigin));

    /// <summary>Registers a fresh user and returns its email, access token and refresh token.</summary>
    public static async Task<Session> RegisterNewAsync(HttpClient client, string accountName = "Test Co")
    {
        var email = NewEmail();
        var response = await RegisterAsync(client, email, accountName: accountName);
        response.EnsureSuccessStatusCode();
        return new Session(email, await AccessTokenAsync(response), RefreshTokenFrom(response)!);
    }

    public static async Task<string> AccessTokenAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("accessToken").GetString()!;
    }

    /// <summary>The refresh cookie set by the response, or null when none (or a deletion) was set.</summary>
    public static string? RefreshTokenFrom(HttpResponseMessage response)
    {
        var cookie = RefreshSetCookie(response);
        return cookie is null || string.IsNullOrEmpty(cookie.Value.Value) ? null : cookie.Value.Value;
    }

    public static SetCookieHeaderValue? RefreshSetCookie(HttpResponseMessage response) =>
        response.Headers.TryGetValues(HeaderNames.SetCookie, out var values)
            ? SetCookieHeaderValue.ParseList(values.ToList()).SingleOrDefault(c => c.Name == RefreshCookie.Name)
            : null;

    public static HttpClient WithBearer(this HttpClient client, string accessToken)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    private static HttpRequestMessage CookieRequest(string url, string? refreshToken, bool csrfHeader, string? origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url);
        if (refreshToken is not null)
        {
            request.Headers.Add(HeaderNames.Cookie, $"{RefreshCookie.Name}={refreshToken}");
        }

        if (csrfHeader)
        {
            request.Headers.Add(RequireCsrfHeaderAttribute.HeaderName, RequireCsrfHeaderAttribute.HeaderValue);
        }

        if (origin is not null)
        {
            request.Headers.Add(HeaderNames.Origin, origin);
        }

        return request;
    }

    public sealed record Session(string Email, string AccessToken, string RefreshToken);
}

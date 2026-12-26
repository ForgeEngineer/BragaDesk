namespace BragaDesk.API.Security;

/// <summary>
/// The refresh token travels only in this cookie: HttpOnly (no script access), Secure, SameSite=Strict, and scoped
/// to the auth path so it is sent to refresh/logout and nowhere else.
/// </summary>
public static class RefreshCookie
{
    public const string Name = "bd_refresh";
    public const string Path = "/api/v1/auth";

    public static string? Read(HttpRequest request) => request.Cookies[Name];

    public static void Write(HttpResponse response, string token, DateTime expiresUtc) =>
        response.Cookies.Append(Name, token, Options(new DateTimeOffset(expiresUtc, TimeSpan.Zero)));

    public static void Delete(HttpResponse response) =>
        response.Cookies.Delete(Name, Options(expires: null));

    private static CookieOptions Options(DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.Strict,
        Path = Path,
        Expires = expires,
        IsEssential = true,
    };
}

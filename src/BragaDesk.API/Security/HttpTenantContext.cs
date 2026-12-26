using BragaDesk.Application.Features.Replies;
using BragaDesk.Application.Interfaces;

namespace BragaDesk.API.Security;

/// <summary>
/// Reads the caller from the validated access token of the current HTTP request. Only where there is no request at all (the
/// check for replies that runs by itself) it is the user that work is for.
/// </summary>
public sealed class HttpTenantContext(IHttpContextAccessor httpContextAccessor, ActingUser acting) : ITenantContext
{
    public Guid? AccountId => httpContextAccessor.HttpContext is { } http ? http.User.GetAccountId() : acting.AccountId;

    public Guid? UserId => httpContextAccessor.HttpContext is { } http ? http.User.GetUserId() : acting.UserId;
}

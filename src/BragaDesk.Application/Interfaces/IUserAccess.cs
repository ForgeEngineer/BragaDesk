namespace BragaDesk.Application.Interfaces;

/// <param name="AccountId">The account the user really belongs to.</param>
public sealed record UserAccess(Guid AccountId, bool IsManager);

/// <summary>
/// What a user may do right now, read from the database each time: a token still says what was true up to 15 minutes ago.
/// </summary>
public interface IUserAccess
{
    /// <summary>Null when there is no such user, they were removed from the team, or their demo account is over.</summary>
    Task<UserAccess?> FindAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Their account is one of the demo, and its time is over.</summary>
    Task<bool> IsOverAsync(Guid userId, CancellationToken cancellationToken);
}

public static class UserAccessExtensions
{
    /// <summary>Whether the caller is an active manager of the account in their token.</summary>
    public static async Task<bool> IsManagerAsync(this IUserAccess access, ITenantContext caller, CancellationToken cancellationToken) =>
        caller.UserId is { } userId
        && await access.FindAsync(userId, cancellationToken) is { IsManager: true } user
        && user.AccountId == caller.AccountId;
}

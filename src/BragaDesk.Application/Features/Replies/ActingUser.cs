namespace BragaDesk.Application.Features.Replies;

/// <summary>
/// For work that runs by itself, one user at a time: whose it is. Only counts where there is no request, so it can never change
/// who a request is from.
/// </summary>
public sealed class ActingUser
{
    public Guid? AccountId { get; private set; }

    public Guid? UserId { get; private set; }

    public void Become(Guid accountId, Guid userId) => (AccountId, UserId) = (accountId, userId);
}

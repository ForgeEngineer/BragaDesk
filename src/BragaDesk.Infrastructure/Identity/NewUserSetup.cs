namespace BragaDesk.Infrastructure.Identity;

/// <summary>What a new user gets besides their row, in the transaction that makes them. Nothing, except in the demo.</summary>
public interface INewUserSetup
{
    Task PrepareAsync(AppUser user, CancellationToken cancellationToken);
}

public sealed class NothingForNewUsers : INewUserSetup
{
    public Task PrepareAsync(AppUser user, CancellationToken cancellationToken) => Task.CompletedTask;
}

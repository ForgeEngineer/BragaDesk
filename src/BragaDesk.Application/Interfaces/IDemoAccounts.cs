using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Auth;
using BragaDesk.Application.Features.Auth.Commands.Register;

namespace BragaDesk.Application.Interfaces;

/// <summary>Makes the accounts of the public demo. Each has an end, and nothing of it is saved when a part fails.</summary>
public interface IDemoAccounts
{
    /// <summary>With the invented data and a user without a password. 409 <c>demo_full</c>.</summary>
    Task<Result<AuthUser>> LookAroundAsync(string timeZoneId, CancellationToken cancellationToken);

    /// <summary>409 <c>demo_full</c>, or whatever the normal registration refuses.</summary>
    Task<Result<AuthUser>> CreateAsync(RegisterCommand user, bool withSampleData, string timeZoneId, CancellationToken cancellationToken);
}

/// <summary>Deletes the accounts of the demo whose time is over, and never anything else.</summary>
public interface IDemoCleanup
{
    /// <summary>One after the other, each completely or not at all, until none is left. How many it deleted.</summary>
    Task<int> RunAsync(CancellationToken cancellationToken);
}

/// <summary>Wakes the cleaning up, without waiting for it.</summary>
public interface IDemoCleanupSignal
{
    void Wake();
}

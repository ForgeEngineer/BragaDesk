namespace BragaDesk.Application.Interfaces;

public interface IDatabaseHealthCheck
{
    /// <summary>True when the database accepts a connection. Must have no side effects.</summary>
    Task<bool> CanConnectAsync(CancellationToken cancellationToken);
}

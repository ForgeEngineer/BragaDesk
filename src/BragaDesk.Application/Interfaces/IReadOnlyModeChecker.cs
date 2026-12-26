namespace BragaDesk.Application.Interfaces;

/// <summary>Tells whether the current account/member may only read.</summary>
public interface IReadOnlyModeChecker
{
    Task<bool> IsReadOnlyAsync(CancellationToken cancellationToken);
}

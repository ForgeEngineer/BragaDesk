using BragaDesk.Application.Interfaces;

namespace BragaDesk.Infrastructure.Services;

/// <summary>
/// STUB: always reports "not read-only". Nothing makes an account read-only yet; the real check
/// (e.g. a read-only member) replaces this when that feature exists.
/// </summary>
public sealed class NotReadOnlyChecker : IReadOnlyModeChecker
{
    public Task<bool> IsReadOnlyAsync(CancellationToken cancellationToken) => Task.FromResult(false);
}

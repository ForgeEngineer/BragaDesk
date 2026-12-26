using BragaDesk.Application.Interfaces;

namespace BragaDesk.IntegrationTests;

/// <summary>An <see cref="IClock"/> a test can pin to a fixed instant.</summary>
public sealed class FakeClock : IClock
{
    private DateTime? _fixedUtc;

    public DateTime UtcNow => _fixedUtc ?? DateTime.UtcNow;

    public void Set(DateTime utc) =>
        _fixedUtc = utc.Kind == DateTimeKind.Utc ? utc : throw new ArgumentException("Use a UTC time.", nameof(utc));

    public void Reset() => _fixedUtc = null;
}

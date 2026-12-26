using BragaDesk.Application.Interfaces;

namespace BragaDesk.Infrastructure.Services;

/// <summary>The real clock (over <see cref="TimeProvider"/>). Integration tests replace <see cref="IClock"/> with a fake.</summary>
public sealed class SystemClock(TimeProvider time) : IClock
{
    public DateTime UtcNow => time.GetUtcNow().UtcDateTime;
}

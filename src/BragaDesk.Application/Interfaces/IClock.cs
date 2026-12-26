namespace BragaDesk.Application.Interfaces;

/// <summary>
/// The current time for handlers. Implemented in Infrastructure over <see cref="TimeProvider"/>; tests swap in a fake.
/// For "today", use <c>ClockExtensions.TodayIn</c> with the account's time zone, never <c>UtcNow.Date</c>.
/// </summary>
public interface IClock
{
    /// <summary>Now, as a UTC <see cref="DateTime"/> (Kind = Utc).</summary>
    DateTime UtcNow { get; }
}

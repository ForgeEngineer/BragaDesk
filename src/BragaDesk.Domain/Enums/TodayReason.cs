namespace BragaDesk.Domain.Enums;

/// <summary>
/// Why something is on Today. The number is the order of importance: 1 comes first (CLAUDE.md §1.6). It is never shown to
/// anyone as a priority. Stored (snoozes) and sent as an integer.
/// </summary>
public enum TodayReason
{
    Replied = 1,
    QuoteExpired = 2,
    TaskOverdue = 3,
    TaskDueToday = 4,
    DealWon = 5,
    FollowUpDue = 6,
    DealNeedsAttention = 7,
    NoReplyAfterAllAttempts = 8,

    /// <summary>Not on the list: a suggestion of the "New people to contact" section that was skipped for now.</summary>
    NewContact = 9,

    /// <summary>Email to them came back. Added later, so its number does not say where it stands: see <see cref="TodayReasons.Rank"/>.</summary>
    AddressFails = 10,
}

public static class TodayReasons
{
    /// <summary>The order on Today: the numbers' own, with a wrong address right after what is due today.</summary>
    public static int Rank(this TodayReason reason) => reason == TodayReason.AddressFails ? ((int)TodayReason.TaskDueToday * 10) + 5 : (int)reason * 10;
}

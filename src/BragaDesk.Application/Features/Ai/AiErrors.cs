using System.Globalization;
using BragaDesk.Application.Common.Results;

namespace BragaDesk.Application.Features.Ai;

/// <summary>Why the AI can't help right now. Everything else in the app keeps working.</summary>
public static class AiErrors
{
    /// <summary>409: the owner has not turned it on.</summary>
    public const string OffCode = "ai_off";

    /// <summary>409: no key or model in the configuration.</summary>
    public const string NotSetUpCode = "ai_not_set_up";
    public const string DailyCapCode = "ai_daily_cap";
    public const string MonthlyCapCode = "ai_monthly_cap";

    /// <summary>503: the provider did not answer, refused, or answered something unusable twice.</summary>
    public const string FailedCode = "ai_failed";

    public static Error Off { get; } = Error.Conflict(OffCode, "AI is off. The account owner can turn it on in Settings.");

    public static Error NotSetUp { get; } = Error.Conflict(NotSetUpCode, "AI is off: it isn't set up on this computer yet.");

    public static Error Failed { get; } = Error.Unavailable(FailedCode, "The AI couldn't help this time.");

    /// <summary>It answered twice, and our checks refused both. The same to the user as <see cref="Failed"/>.</summary>
    public static Error Unusable { get; } = Failed with { Message = "The AI's answer didn't pass our checks, so it wasn't used." };

    public static Error DailyCap(decimal cap) =>
        Error.LimitReached(DailyCapCode, $"AI has reached today's limit of {Dollars(cap)}. It starts again tomorrow; everything else works as usual.");

    public static Error MonthlyCap(decimal cap) =>
        Error.LimitReached(MonthlyCapCode, $"AI has reached this month's limit of {Dollars(cap)}. It starts again next month; everything else works as usual.");

    private static string Dollars(decimal amount) => amount.ToString("$0.00", CultureInfo.InvariantCulture);
}

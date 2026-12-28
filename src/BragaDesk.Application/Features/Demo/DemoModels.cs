using BragaDesk.Application.Common.Results;

namespace BragaDesk.Application.Features.Demo;

/// <summary>Whether this app is the public demo (<c>Demo__Enabled</c>), and how many accounts it holds at once.</summary>
public sealed record DemoMode(bool IsOn, int MaxAccounts)
{
    public static DemoMode Off { get; } = new(false, 0);
}

/// <summary>What a user of the demo is told about their account. Null everywhere else.</summary>
/// <param name="EndsUtc">Then everything is deleted.</param>
/// <param name="CanSignInAgain">False for a visitor who only looks around: they have no password.</param>
public sealed record DemoDto(DateTime EndsUtc, bool HasSampleData, bool CanSignInAgain);

/// <summary>Saving would give an account of the demo more than it may have. The message is for the user.</summary>
public sealed class DemoLimitException(string message) : Exception(message);

/// <summary>Stable codes, all of the public demo only.</summary>
public static class DemoErrors
{
    /// <summary>409: as many demo accounts as there may be at once.</summary>
    public const string FullCode = "demo_full";

    /// <summary>409: this account has as many of something as it may have.</summary>
    public const string LimitCode = "demo_limit";

    /// <summary>409: something the demo never does.</summary>
    public const string NotInDemoCode = "not_in_demo";

    /// <summary>409: the AI of the demo knows only its prepared examples.</summary>
    public const string OnlyExamplesCode = "demo_examples_only";

    /// <summary>401: the time of this account is over.</summary>
    public const string EndedCode = "auth.demo_ended";

    public static Error Full { get; } = Error.LimitReached(
        FullCode, "The demo has as many visitors as it can hold right now. Places get free every hour, so please try again later.");

    public static Error OnlyExamples { get; } = Error.Conflict(
        OnlyExamplesCode, "In this demo the AI knows only the three examples. Your own text goes into the normal form, where you fill in the rest.");

    public static Error Ended { get; } = Error.Unauthorized(EndedCode, "The time of this demo account is over, and everything in it is deleted. You can start again.");
}

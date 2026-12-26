namespace BragaDesk.Infrastructure.Options;

/// <summary>
/// Bound from <c>Anthropic</c>. All optional: without a key or a model the AI features say they are off and the rest of the
/// app works. The model names live only in the configuration.
/// </summary>
public sealed class AnthropicOptions
{
    public const string SectionName = "Anthropic";

    /// <summary>Never logged, printed or returned.</summary>
    public string? ApiKey { get; set; }

    /// <summary>Reads what the user typed: fast and cheap.</summary>
    public string? CaptureModel { get; set; }

    /// <summary>Writes the drafts.</summary>
    public string? DraftModel { get; set; }

    /// <summary>For one call. The user is waiting, and can always write it themselves.</summary>
    public int TimeoutSeconds { get; set; } = 40;
}

/// <summary>Bound from <c>Dev</c>. Only a Debug build has the fakes.</summary>
public sealed class DevOptions
{
    public const string SectionName = "Dev";

    /// <summary>Answers from a made-up AI on this computer: no key, no cost, nothing sent.</summary>
    public bool FakeAi { get; set; }

    /// <summary>A made-up mail server: every email is "sent" without leaving this computer.</summary>
    public bool FakeMail { get; set; }
}

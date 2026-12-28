namespace BragaDesk.API.Options;

/// <summary>The public demo. Bound from <c>Demo</c>; without <c>Demo__Enabled</c> nothing of it exists.</summary>
public sealed class DemoOptions
{
    public const string SectionName = "Demo";

    /// <summary>Limits for "Look around" and "Create an account", per visitor address. Each has its own count.</summary>
    public const string LookAroundPolicy = "demo-look-around";
    public const string RegisterPolicy = "demo-register";

    public bool Enabled { get; set; }

    /// <summary>Demo accounts at once; those that ended don't count.</summary>
    public int MaxAccounts { get; set; } = 500;

    /// <summary>For each visitor address. An office or a school is one address for many people.</summary>
    public int LookAroundPerHour { get; set; } = 20;

    public int RegisterPerHour { get; set; } = 20;
}

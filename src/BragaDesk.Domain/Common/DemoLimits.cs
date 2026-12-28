namespace BragaDesk.Domain.Common;

/// <summary>
/// The numbers of the public demo (CLAUDE.md §1.30). How many rows an account may have counts deleted ones too: the user no
/// longer sees them, but they still take room.
/// </summary>
public static class DemoLimits
{
    /// <summary>"Look around": one press, no form.</summary>
    public const int LookAroundHours = 24;

    /// <summary>"Create an account": the account and everybody in it.</summary>
    public const int AccountDays = 7;

    public const int People = 10;

    public const int ImportRows = 200;

    public const int Companies = 300;

    public const int Contacts = 1_000;

    public const int Deals = 300;

    public const int Activities = 3_000;

    public const int Tasks = 1_000;

    public const int Templates = 50;

    public const int Emails = 500;

    public const int Links = 100;

    public const int Snoozes = 1_000;

    /// <summary>Per user. One is made each time a page is opened or a quarter of an hour passes.</summary>
    public const int SignIns = 5_000;
}

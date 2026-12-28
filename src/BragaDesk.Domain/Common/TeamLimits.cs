namespace BragaDesk.Domain.Common;

/// <summary>The numbers of a team (CLAUDE.md §6: one place for each).</summary>
public static class TeamLimits
{
    /// <summary>Active people in an account, open invites included.</summary>
    public const int MaxPeople = 25;

    public const int InviteDays = 7;

    public const int ResetHours = 24;

    /// <summary>For a link made with tools/reset-password.ps1. Shorter, because it also opens the account of a manager.</summary>
    public const int ServerResetHours = 1;
}

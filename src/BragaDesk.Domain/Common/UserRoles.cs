namespace BragaDesk.Domain.Common;

/// <summary>
/// The roles a user can have in their Account. The user who registers (and so creates the Account) is the Owner.
/// Members join through invites, which are deferred (CLAUDE.md §1.9).
/// </summary>
public static class UserRoles
{
    public const string Owner = "Owner";
    public const string Member = "Member";

    public static IReadOnlyList<string> All { get; } = [Owner, Member];
}

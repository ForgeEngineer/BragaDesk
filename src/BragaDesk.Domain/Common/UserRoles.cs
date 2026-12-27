namespace BragaDesk.Domain.Common;

/// <summary>
/// The roles a user can have in their Account. On screen an Owner is called "Manager"; an account can have several. Whoever
/// registers (and so creates the Account) is the first. Everybody else joins through an invite (<c>TeamLink</c>).
/// </summary>
public static class UserRoles
{
    public const string Owner = "Owner";
    public const string Member = "Member";

    public static IReadOnlyList<string> All { get; } = [Owner, Member];
}

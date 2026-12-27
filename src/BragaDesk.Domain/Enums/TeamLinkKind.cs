namespace BragaDesk.Domain.Enums;

public enum TeamLinkKind
{
    /// <summary>For somebody new: they choose a name and a password and are on the team.</summary>
    Invite = 1,

    /// <summary>For a member who forgot their password: they choose another one.</summary>
    PasswordReset = 2,
}

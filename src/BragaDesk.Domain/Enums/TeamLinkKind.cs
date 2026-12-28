namespace BragaDesk.Domain.Enums;

public enum TeamLinkKind
{
    /// <summary>For somebody new: they choose a name and a password and are on the team.</summary>
    Invite = 1,

    /// <summary>For a member who forgot their password: they choose another one.</summary>
    PasswordReset = 2,

    /// <summary>
    /// For a user no manager can help, above all the only manager: made with tools/reset-password.ps1 by whoever has the settings
    /// of the server, never by the app. Works for any role.
    /// </summary>
    ServerReset = 3,
}

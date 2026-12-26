using Microsoft.AspNetCore.Identity;

namespace BragaDesk.Infrastructure.Identity;

/// <summary>Identity rules: email-only sign-in, strong passwords, lockout. Used by the composition root.</summary>
public static class IdentitySetup
{
    public const int PasswordMinLength = 12;
    public const int PasswordMinUniqueChars = 5;
    public const int MaxFailedAttempts = 5;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    public static void Configure(IdentityOptions options)
    {
        options.Password.RequiredLength = PasswordMinLength;
        options.Password.RequiredUniqueChars = PasswordMinUniqueChars;
        options.Password.RequireUppercase = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireDigit = true;
        options.Password.RequireNonAlphanumeric = true;

        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = MaxFailedAttempts;
        options.Lockout.DefaultLockoutTimeSpan = LockoutDuration;

        // UserName is always the email. Email format is checked by the command validators, so Identity's
        // user-name character whitelist (which rejects valid emails such as o'neil@…) is turned off.
        options.User.RequireUniqueEmail = true;
        options.User.AllowedUserNameCharacters = string.Empty;

        // No email confirmation yet (deferred, CLAUDE.md §1.9).
        options.SignIn.RequireConfirmedEmail = false;
        options.SignIn.RequireConfirmedAccount = false;
    }
}

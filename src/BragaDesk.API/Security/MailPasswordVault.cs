using System.Security.Cryptography;
using BragaDesk.API.Options;
using BragaDesk.Application.Common.Diagnostics;
using BragaDesk.Application.Interfaces;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace BragaDesk.API.Security;

/// <summary>
/// ASP.NET Core Data Protection. The user's id is part of the purpose, so an encrypted password copied to another user's row
/// can't be read there. The keys themselves are locked by Windows for the user the app runs as. A server may not allow that; then
/// there is no vault, and no password is ever saved with less protection instead.
/// </summary>
public sealed class MailPasswordVault(IDataProtectionProvider provider, IOptions<MailKeysOptions> options, TimeProvider clock, ILogger<MailPasswordVault> logger)
    : IMailPasswordVault
{
    private const string Purpose = "BragaDesk.MailboxPassword.v1";
    private static readonly TimeSpan TryAgainAfter = TimeSpan.FromMinutes(1);

    private readonly Lock _turn = new();
    private volatile bool _works;
    private bool _said;
    private DateTimeOffset _tryAgain = DateTimeOffset.MinValue;

    public MailVaultState State => !options.Value.IsSet ? MailVaultState.NoFolder : Works() ? MailVaultState.Ready : MailVaultState.CantProtect;

    public string Protect(Guid userId, string password) => For(userId).Protect(password);

    public string? Unprotect(Guid userId, string protectedPassword)
    {
        try
        {
            return For(userId).Unprotect(protectedPassword);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null; // the keys are gone, or it was never this user's
        }
    }

    private IDataProtector For(Guid userId) => provider.CreateProtector(Purpose, userId.ToString("N"));

    /// <summary>Tried for real, once: only then is it known whether the folder can be written to and Windows locks the keys.</summary>
    private bool Works()
    {
        if (_works)
        {
            return true;
        }

        lock (_turn)
        {
            if (_works || clock.GetUtcNow() < _tryAgain)
            {
                return _works;
            }

            try
            {
                if (!OperatingSystem.IsWindows())
                {
                    throw new PlatformNotSupportedException(); // the keys would lie in the folder unlocked
                }

                const string text = "works";
                var protector = For(Guid.Empty);
                _works = protector.Unprotect(protector.Protect(text)) == text;
            }
            catch (Exception ex)
            {
                _tryAgain = clock.GetUtcNow() + TryAgainAfter;
                if (!_said)
                {
                    logger.LogError(
                        "Mailboxes are off: the keys for their passwords can't be protected or saved here (DataProtection:KeysPath). Check that the app may write to that folder, "
                        + "and that the server loads a user profile for it. Everything else works. {Exception}", SafeException.Describe(ex));
                    _said = true;
                }
            }

            return _works;
        }
    }
}

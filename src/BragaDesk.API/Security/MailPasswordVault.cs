using System.Security.Cryptography;
using BragaDesk.API.Options;
using BragaDesk.Application.Interfaces;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace BragaDesk.API.Security;

/// <summary>
/// ASP.NET Core Data Protection. The user's id is part of the purpose, so an encrypted password copied to another user's row
/// can't be read there.
/// </summary>
public sealed class MailPasswordVault(IDataProtectionProvider provider, IOptions<MailKeysOptions> options) : IMailPasswordVault
{
    private const string Purpose = "BragaDesk.MailboxPassword.v1";

    public bool IsReady => options.Value.IsSet;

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
}

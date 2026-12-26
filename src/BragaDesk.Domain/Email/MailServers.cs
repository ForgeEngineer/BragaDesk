using System.Net;
using System.Net.Sockets;

namespace BragaDesk.Domain.Email;

/// <param name="SaveCopy">False when this provider already puts what it sends in the Sent folder.</param>
/// <param name="Note">Something the user should know about this provider, or null.</param>
public sealed record SuggestedMailServers(string SmtpHost, int SmtpPort, string ImapHost, int ImapPort, bool SaveCopy, string? Note);

/// <summary>Which mail servers may be used, and the usual ones for an address.</summary>
public static class MailServers
{
    public const int HostMaxLength = 253;

    public const int SmtpTls = 465;
    public const int SmtpStartTls = 587;
    public const int ImapTls = 993;
    public const int ImapStartTls = 143;

    public static readonly IReadOnlyList<int> SmtpPorts = [SmtpTls, SmtpStartTls];
    public static readonly IReadOnlyList<int> ImapPorts = [ImapTls, ImapStartTls];

    private const string AppPassword = "needs an app password here, not your normal one. You create it in your account's security settings.";

    private const string Microsoft = "Microsoft may refuse a password from other apps, even the right one. If the test says so, this mailbox can't be connected yet.";

    /// <summary>Encrypted from the first byte on these ports; on every other one the connection must switch to encryption first.</summary>
    public static bool IsEncryptedFromTheStart(int port) => port is SmtpTls or ImapTls;

    /// <summary>The usual servers for an address, to start from. Null when it is not an address.</summary>
    public static SuggestedMailServers? Suggest(string? address)
    {
        var trimmed = address?.Trim();
        if (!HeaderText.IsAddress(trimmed))
        {
            return null;
        }

        var domain = HeaderText.DomainOf(trimmed!);
        return domain switch
        {
            "gmail.com" or "googlemail.com" => new("smtp.gmail.com", SmtpTls, "imap.gmail.com", ImapTls, false, $"Gmail {AppPassword}"),
            "outlook.com" or "hotmail.com" or "live.com" or "msn.com" =>
                new("smtp-mail.outlook.com", SmtpStartTls, "outlook.office365.com", ImapTls, false, Microsoft),
            "yahoo.com" or "ymail.com" => new("smtp.mail.yahoo.com", SmtpTls, "imap.mail.yahoo.com", ImapTls, true, $"Yahoo {AppPassword}"),
            "aol.com" => new("smtp.aol.com", SmtpTls, "imap.aol.com", ImapTls, true, $"AOL {AppPassword}"),
            "icloud.com" or "me.com" or "mac.com" => new("smtp.mail.me.com", SmtpStartTls, "imap.mail.me.com", ImapTls, true, $"iCloud {AppPassword}"),
            _ => new($"mail.{domain}", SmtpTls, $"mail.{domain}", ImapTls, true,
                "A first guess for your own domain. Your email provider's help page has the exact names; with Google Workspace they are smtp.gmail.com and imap.gmail.com."),
        };
    }

    /// <summary>A server name such as mail.example.com: never a number address or a name of this computer.</summary>
    public static bool IsServerName(string? host) =>
        host is { Length: > 0 and <= HostMaxLength }
        && Uri.CheckHostName(host) == UriHostNameType.Dns
        && host.Contains('.')
        && !host.EndsWith('.')
        && host.All(char.IsAscii)
        && !host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// False for every address that is not on the public internet: this computer, private networks, link-local, reserved and
    /// multicast ones, also when written inside an IPv6 address. Users type the server's name, and it must not lead to a
    /// machine behind our own firewall.
    /// </summary>
    public static bool IsPublic(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        var b = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv4MappedToIPv6)
            {
                return IsPublic(address.MapToIPv4());
            }

            // Only 2000::/3 is public. Inside it, 6to4 (2002::/16) carries an IPv4 address; Teredo and documentation are not real servers.
            if ((b[0] & 0xE0) != 0x20)
            {
                return IsNat64(b) && IsPublic(new IPAddress(b.AsSpan(12, 4)));
            }

            return (b[0], b[1], b[2], b[3]) switch
            {
                (0x20, 0x02, _, _) => IsPublic(new IPAddress(b.AsSpan(2, 4))),
                (0x20, 0x01, 0, 0) or (0x20, 0x01, 0x0D, 0xB8) => false,
                _ => true,
            };
        }

        return (b[0], b[1], b[2]) switch
        {
            (0 or 10 or 127, _, _) => false,
            (100, >= 64 and <= 127, _) => false, // shared by providers
            (169, 254, _) => false,
            (172, >= 16 and <= 31, _) => false,
            (192, 168, _) => false,
            (192, 0, 0 or 2) => false,
            (198, 18 or 19, _) => false,
            (198, 51, 100) or (203, 0, 113) => false,
            ( >= 224, _, _) => false,
            _ => true,
        };
    }

    // 64:ff9b::/96, how an IPv6-only network reaches an IPv4 server.
    private static bool IsNat64(byte[] b) => b[0] == 0 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B && b.AsSpan(4, 8).IndexOfAnyExcept((byte)0) < 0;
}

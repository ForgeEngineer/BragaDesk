using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using BragaDesk.Infrastructure.Mail;
using SmtpServer;
using SmtpServer.Authentication;
using SmtpServer.ComponentModel;
using SmtpServer.Mail;
using SmtpServer.Protocol;
using SmtpServer.Storage;

namespace BragaDesk.IntegrationTests.Email;

/// <summary>
/// Mail servers on this computer, on free ports: a real SMTP one (encrypted, with sign-in) and a small IMAP one. What arrives
/// is kept byte for byte. Nothing here ever leaves the machine.
/// </summary>
public sealed class MailLab : IDisposable
{
    public const string Password = "M4ilbox-Secret-Pass";

    private readonly CancellationTokenSource _stop = new();
    private readonly TcpListener _imap = new(IPAddress.Loopback, 0);
    private readonly ConcurrentDictionary<string, LabMailbox> _mailboxes = new();

    public MailLab()
    {
        (Root, Certificate) = MakeCertificates();
        SmtpPort = FreePort();
        var options = new SmtpServerOptionsBuilder()
            .ServerName("localhost")
            .MaxAuthenticationAttempts(10)
            .Endpoint(e => e.Endpoint(new IPEndPoint(IPAddress.Loopback, SmtpPort)).Certificate(Certificate).AuthenticationRequired())
            .Build();
        var services = new ServiceProvider();
        services.Add((IUserAuthenticator)new DelegatingUserAuthenticator((_, _, password) => password == Password));
        services.Add((IMailboxFilter)new Filter(this));
        services.Add((IMessageStore)new Store(this));
        _ = new SmtpServer.SmtpServer(options, services).StartAsync(_stop.Token);

        _imap.Start();
        ImapPort = ((IPEndPoint)_imap.LocalEndpoint).Port;
        _ = Task.Run(ServeImapAsync);
    }

    public X509Certificate2 Root { get; }

    public X509Certificate2 Certificate { get; }

    public int SmtpPort { get; }

    public int ImapPort { get; }

    /// <summary>Everything the SMTP server took: who the envelope said it was for, and the message.</summary>
    public ConcurrentQueue<(string From, string To, string Raw)> Arrived { get; } = new();

    /// <summary>What was put in the Sent folder.</summary>
    public ConcurrentQueue<string> Copies { get; } = new();

    public bool HasSentFolder { get; set; } = true;

    /// <summary>What a user receives, by the username they sign in with.</summary>
    public LabMailbox Mailbox(string username) => _mailboxes.GetOrAdd(username, _ => new LabMailbox());

    public List<(string From, string To, string Raw)> To(string address) =>
        Arrived.Where(m => string.Equals(m.To, address, StringComparison.OrdinalIgnoreCase)).ToList();

    public void Dispose()
    {
        _stop.Cancel();
        _imap.Stop();
    }

    // The first part of the address says how the server behaves.
    private sealed class Filter(MailLab lab) : MailboxFilter
    {
        public override Task<bool> CanAcceptFromAsync(ISessionContext context, IMailbox from, int size, CancellationToken cancellationToken)
        {
            context.Properties["lab"] = lab;
            return Task.FromResult(true);
        }

        public override Task<bool> CanDeliverToAsync(ISessionContext context, IMailbox to, IMailbox from, CancellationToken cancellationToken)
        {
            if (to.User.StartsWith("drop-before", StringComparison.Ordinal))
            {
                HangUp(context);
            }

            return to.User.StartsWith("later", StringComparison.Ordinal)
                ? throw new SmtpResponseException(new SmtpResponse(SmtpReplyCode.MailboxUnavailable - 100, "try later"))
                : Task.FromResult(!to.User.StartsWith("refused", StringComparison.Ordinal));
        }
    }

    private sealed class Store(MailLab lab) : MessageStore
    {
        public override Task<SmtpResponse> SaveAsync(ISessionContext context, IMessageTransaction transaction, ReadOnlySequence<byte> buffer, CancellationToken cancellationToken)
        {
            var to = Assert.Single(transaction.To);
            if (to.User.StartsWith("spam", StringComparison.Ordinal))
            {
                return Task.FromResult(new SmtpResponse(SmtpReplyCode.TransactionFailed, "looks like spam to " + to.User));
            }

            lab.Arrived.Enqueue(($"{transaction.From.User}@{transaction.From.Host}", $"{to.User}@{to.Host}", Encoding.Latin1.GetString(buffer.ToArray())));
            if (to.User.StartsWith("drop-after", StringComparison.Ordinal))
            {
                HangUp(context); // taken, but the answer never gets back
            }

            return Task.FromResult(SmtpResponse.Ok);
        }
    }

    private static void HangUp(ISessionContext context)
    {
        ((IDisposable)context.Pipe).Dispose();
        throw new IOException("hung up");
    }

    private async Task ServeImapAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _imap.AcceptTcpClientAsync(_stop.Token);
            }
            catch (Exception)
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                using (client)
                {
                    try
                    {
                        await TalkImapAsync(client.GetStream());
                    }
                    catch (IOException)
                    {
                        // The other side left.
                    }
                }
            });
        }
    }

    // Just enough IMAP for a sign-in, the folder list and one APPEND; reading is in LabMailbox.
    private async Task TalkImapAsync(Stream stream)
    {
        var secure = false;
        LabMailbox? mailbox = null;
        var folder = string.Empty;
        async Task SayAsync(string line) => await stream.WriteAsync(Encoding.Latin1.GetBytes(line + "\r\n"));
        string Capabilities() => secure ? "IMAP4rev1 AUTH=PLAIN SASL-IR SPECIAL-USE" : "IMAP4rev1 STARTTLS LOGINDISABLED";
        await SayAsync($"* OK [CAPABILITY {Capabilities()}] ready");
        while (await ReadLineAsync(stream) is { } line)
        {
            var words = line.Split(' ');
            var (tag, command) = (words[0], words.Length > 1 ? words[1].ToUpperInvariant() : string.Empty);
            if (!command.StartsWith("AUTH", StringComparison.Ordinal))
            {
                mailbox?.Commands.Enqueue(line[(tag.Length + 1)..]);
            }

            if (mailbox?.Answer(line[(tag.Length + 1)..], ref folder) is { } read)
            {
                await stream.WriteAsync(read);
                await SayAsync(command == "EXAMINE" ? $"{tag} OK [READ-ONLY] done" : $"{tag} OK done");
                continue;
            }

            switch (command)
            {
                case "CAPABILITY":
                    await SayAsync($"* CAPABILITY {Capabilities()}");
                    await SayAsync($"{tag} OK done");
                    break;
                case "STARTTLS":
                    await SayAsync($"{tag} OK go");
                    var tls = new SslStream(stream);
                    await tls.AuthenticateAsServerAsync(Certificate);
                    (stream, secure) = (tls, true);
                    break;
                case "AUTHENTICATE" when secure && words.Length > 3:
                    var given = Encoding.UTF8.GetString(Convert.FromBase64String(words[3])).Split('\0');
                    mailbox = given[^1] == Password ? Mailbox(given[1]) : null;
                    await SayAsync(given[^1] == Password ? $"{tag} OK [CAPABILITY {Capabilities()}] welcome" : $"{tag} NO [AUTHENTICATIONFAILED] wrong");
                    break;
                case "AUTHENTICATE" or "LOGIN":
                    await SayAsync($"{tag} NO [AUTHENTICATIONFAILED] only PLAIN, and encrypted");
                    break;
                case "LIST" or "XLIST":
                    if (line.Contains("INBOX", StringComparison.OrdinalIgnoreCase) || line.Contains('*'))
                    {
                        await SayAsync("* LIST (\\HasNoChildren) \"/\" INBOX");
                    }

                    if (HasSentFolder && !line.EndsWith("\"\"", StringComparison.Ordinal) && !line.Contains("INBOX", StringComparison.OrdinalIgnoreCase))
                    {
                        await SayAsync("* LIST (\\HasNoChildren \\Sent) \"/\" \"Sent Items\"");
                        await SayAsync("* LIST (\\HasNoChildren \\Junk) \"/\" Junk");
                    }

                    await SayAsync($"{tag} OK done");
                    break;
                case "APPEND":
                    var size = int.Parse(line[(line.LastIndexOf('{') + 1)..].TrimEnd('}', '+'));
                    await SayAsync("+ go on");
                    var bytes = new byte[size];
                    await stream.ReadExactlyAsync(bytes);
                    await ReadLineAsync(stream);
                    Copies.Enqueue(Encoding.Latin1.GetString(bytes));
                    await SayAsync($"{tag} OK done");
                    break;
                case "LOGOUT":
                    await SayAsync("* BYE");
                    await SayAsync($"{tag} OK done");
                    return;
                default:
                    await SayAsync($"{tag} OK done");
                    break;
            }
        }
    }

    private static async Task<string?> ReadLineAsync(Stream stream)
    {
        var line = new List<byte>();
        var one = new byte[1];
        while (await stream.ReadAsync(one) == 1)
        {
            if (one[0] == '\n')
            {
                return Encoding.Latin1.GetString([.. line]).TrimEnd('\r');
            }

            line.Add(one[0]);
        }

        return null;
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    // A certificate authority nobody trusts, and a certificate it gave to "localhost".
    private static (X509Certificate2 Root, X509Certificate2 Server) MakeCertificates()
    {
        var (from, to) = (DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(2));
        using var rootKey = RSA.Create(2048);
        var root = new CertificateRequest("CN=BragaDesk test authority", rootKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        root.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var authority = root.CreateSelfSigned(from, to);

        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        request.CertificateExtensions.Add(names.Build());
        using var signed = request.Create(authority, from.AddMinutes(1), to.AddMinutes(-1), Guid.NewGuid().ToByteArray());
        using var withKey = signed.CopyWithPrivateKey(key);

        // Windows can use the key for a server only after it was stored and read again.
        return (
            X509CertificateLoader.LoadCertificate(authority.Export(X509ContentType.Cert)),
            X509CertificateLoader.LoadPkcs12(withKey.Export(X509ContentType.Pkcs12), null, X509KeyStorageFlags.Exportable));
    }
}

/// <summary>Trusts the lab's own authority and nothing else; the name must still be right.</summary>
public sealed class LabTrust(X509Certificate2 root) : MailTrust
{
    public override bool Accepts(X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
    {
        if ((errors & ~SslPolicyErrors.RemoteCertificateChainErrors) != 0 || certificate is null)
        {
            return false;
        }

        using var own = new X509Chain();
        own.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        own.ChainPolicy.CustomTrustStore.Add(root);
        own.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        using var received = X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
        return own.Build(received);
    }
}

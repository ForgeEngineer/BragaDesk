using System.Net;
using System.Net.Sockets;
using System.Text;
using BragaDesk.Application.Common.Diagnostics;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Email;
using BragaDesk.Domain.Enums;
using MailKit;
using MailKit.Net.Imap;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using MimeKit;

namespace BragaDesk.Infrastructure.Mail;

/// <summary>
/// The user's own mail servers, through MailKit. Always encrypted: from the start on 465 and 993, otherwise the connection must
/// switch to encryption before anything is said. Logs ids, outcomes and reply numbers only: never a server's text, which can
/// quote an address.
/// </summary>
/// <param name="lookUp">How a server's name becomes addresses: normally the system's DNS. Tests pass their own.</param>
public sealed class MailKitMailClient(
    MailSafety safety, MailTrust trust, ILogger<MailKitMailClient> logger, Func<string, CancellationToken, Task<IPAddress[]>>? lookUp = null) : IMailClient
{
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _lookUp = lookUp ?? Dns.GetHostAddressesAsync;

    // Together well under EmailRecovery.AbandonedAfter: an email on its way is never taken for a lost one.
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan SignInTimeout = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(90);
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromMinutes(4);
    private static readonly TimeSpan CopyTimeout = TimeSpan.FromSeconds(30);

    // For servers that don't say which folder it is.
    private static readonly string[] SentNames = ["Sent", "Sent Items", "Sent Messages", "Sent Mail", "Enviados", "Elementos enviados"];

    private static readonly string[] SpamNames = ["Spam", "Junk", "Junk Email", "Junk E-mail", "Bulk Mail", "Correo no deseado"];

    public async Task<MailCheck> CheckAsync(MailServer server, CancellationToken cancellationToken)
    {
        var sending = await CheckPartAsync(async ct =>
        {
            using var smtp = new SmtpClient();
            await SignInAsync(smtp, server.SmtpHost, server.SmtpPort, MailServers.SmtpPorts, server, ct);
            await LeaveAsync(smtp);
        }, cancellationToken);
        if (server.ImapHost is not { } imapHost || server.ImapPort is not { } imapPort)
        {
            return new MailCheck(sending, null, null);
        }

        bool? found = null;
        var incoming = await CheckPartAsync(async ct =>
        {
            using var imap = new ImapClient();
            await SignInAsync(imap, imapHost, imapPort, MailServers.ImapPorts, server, ct);
            found = await FindSentFolderAsync(imap, ct) is not null;
            await LeaveAsync(imap);
        }, cancellationToken);
        return new MailCheck(sending, incoming, incoming.Problem is null ? found : null);
    }

    public async Task<MailSendResult> SendAsync(MailServer server, OutgoingEmail email)
    {
        var result = await TrySendAsync(server, email);
        logger.Log(
            result.Outcome == MailOutcome.Accepted ? LogLevel.Information : LogLevel.Warning,
            "Email {EmailId}: {Outcome}, problem {Problem}, reply {ReplyCode}", email.Id, result.Outcome, result.Problem, result.ReplyCode);
        return result;
    }

    public async Task<MailProblem?> ReadAsync(MailServer server, Func<IMailReader, CancellationToken, Task> work, CancellationToken cancellationToken)
    {
        if (server.ImapHost is not { } host || server.ImapPort is not { } port)
        {
            return MailProblem.ServerNotFound;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(SignInTimeout);
        using var imap = new ImapClient();
        try
        {
            await SignInAsync(imap, host, port, MailServers.ImapPorts, server, timeout.Token);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            var (problem, _) = Explain(ex);
            logger.LogWarning("Reading a mailbox: {Problem}, {Exception}", problem, SafeException.Describe(ex));
            return problem;
        }

        try
        {
            timeout.CancelAfter(ReadTimeout);
            await work(new MailKitMailReader((folder, ct) => FindFolderAsync(imap, folder, ct)), timeout.Token);
            await LeaveAsync(imap);
            return null;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested
            && ex is IOException or SocketException or ProtocolException or CommandException or ServiceNotConnectedException
                or ServiceNotAuthenticatedException or FolderNotFoundException or OperationCanceledException)
        {
            // What was read until here is saved; the next check goes on from there.
            logger.LogWarning("Reading a mailbox stopped: {Exception}", SafeException.Describe(ex));
            return MailProblem.ReadingStopped;
        }
    }

    public async Task<bool> SaveCopyAsync(MailServer server, OutgoingEmail email)
    {
        if (server.ImapHost is not { } host || server.ImapPort is not { } port)
        {
            return false;
        }

        try
        {
            using var timeout = new CancellationTokenSource(CopyTimeout);
            using var imap = new ImapClient();
            await SignInAsync(imap, host, port, MailServers.ImapPorts, server, timeout.Token);
            if (await FindSentFolderAsync(imap, timeout.Token) is not { } sent)
            {
                logger.LogWarning("Email {EmailId}: no Sent folder for the copy", email.Id);
                return false;
            }

            using var message = Build(email);
            await sent.AppendAsync(new AppendRequest(message, MessageFlags.Seen, new DateTimeOffset(email.DateUtc)), timeout.Token);
            await LeaveAsync(imap);
            return true;
        }
        catch (Exception ex)
        {
            // The email itself was sent: nothing that goes wrong here may change that.
            logger.LogWarning("Email {EmailId}: the copy was not saved: {Exception}", email.Id, SafeException.Describe(ex));
            return false;
        }
    }

    private async Task<MailSendResult> TrySendAsync(MailServer server, OutgoingEmail email)
    {
        using var smtp = new SmtpClient();
        using var message = Build(email);
        try
        {
            using var signingIn = new CancellationTokenSource(SignInTimeout);
            await SignInAsync(smtp, server.SmtpHost, server.SmtpPort, MailServers.SmtpPorts, server, signingIn.Token);
        }
        catch (Exception ex)
        {
            var (problem, code) = Explain(ex);
            return new(MailOutcome.NotSent, problem, code);
        }

        // One sender and one recipient, said explicitly instead of being read from the headers.
        var request = new TrackedRequest(message, new MailboxAddress(null, email.FromAddress), [new MailboxAddress(null, email.ToAddress)]);
        try
        {
            using var sending = new CancellationTokenSource(SendTimeout);
            await smtp.SendAsync(FormatOptions.Default, request, sending.Token);
        }
        catch (Exception ex) when (!request.Accepted)
        {
            // An answer that says no is certain. Without an answer, once the text was on its way, nobody can know.
            if (ex is not CommandException && request.HandedOver)
            {
                return new(MailOutcome.Unknown);
            }

            var (problem, code) = Explain(ex, MailProblem.ConnectionLost);
            return new(MailOutcome.NotSent, problem, code);
        }
        catch (Exception)
        {
            // It was taken; only what came after went wrong.
        }

        await LeaveAsync(smtp);
        return new(MailOutcome.Accepted);
    }

    private async Task<MailPartCheck> CheckPartAsync(Func<CancellationToken, Task> check, CancellationToken cancellationToken)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(SignInTimeout);
            await check(timeout.Token);
            return new MailPartCheck(null);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            var (problem, code) = Explain(ex);
            logger.LogWarning("Checking a mailbox: {Problem}, reply {ReplyCode}, {Exception}", problem, code, SafeException.Describe(ex));
            return new MailPartCheck(problem, code);
        }
    }

    private async Task SignInAsync(IMailService client, string host, int port, IReadOnlyList<int> standardPorts, MailServer server, CancellationToken ct)
    {
        if (!safety.AllowPrivateServers && (!MailServers.IsServerName(host) || !standardPorts.Contains(port)))
        {
            throw new MailProblemException(MailProblem.AddressNotAllowed);
        }

        var refused = false;
        client.ServerCertificateValidationCallback = (_, certificate, chain, errors) =>
        {
            refused = !trust.Accepts(certificate, chain, errors);
            return !refused;
        };

        var socket = await ConnectAsync(host, port, ct);
        try
        {
            // The name goes along: the certificate must be for it, not for the number we connected to.
            var encryption = MailServers.IsEncryptedFromTheStart(port) ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
            await client.ConnectAsync(socket, host, port, encryption, ct);
        }
        catch (Exception ex)
        {
            socket.Dispose();
            throw ex switch
            {
                _ when refused => new MailProblemException(MailProblem.BadCertificate, ex),
                NotSupportedException or SslHandshakeException => new MailProblemException(MailProblem.NotEncrypted, ex),
                _ => ex,
            };
        }

        await client.AuthenticateAsync(Encoding.UTF8, server.Username, server.Password, ct);
    }

    // Looks the name up once and connects to exactly the addresses that were checked. Looking it up again when connecting could
    // give another answer (a name that points inside our network the second time).
    private async Task<Socket> ConnectAsync(string host, int port, CancellationToken ct)
    {
        IPAddress[] addresses;
        try
        {
            addresses = await _lookUp(host, ct);
        }
        catch (SocketException ex)
        {
            throw new MailProblemException(MailProblem.ServerNotFound, ex);
        }

        if (addresses.Length == 0)
        {
            throw new MailProblemException(MailProblem.ServerNotFound);
        }

        if (!safety.AllowPrivateServers && !addresses.All(MailServers.IsPublic))
        {
            throw new MailProblemException(MailProblem.AddressNotAllowed);
        }

        Exception? last = null;
        foreach (var address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(ConnectTimeout);
                await socket.ConnectAsync(new IPEndPoint(address, port), timeout.Token);
                return socket;
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException && !ct.IsCancellationRequested)
            {
                socket.Dispose();
                last = ex;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        throw new MailProblemException(MailProblem.CannotConnect, last);
    }

    private static Task<IMailFolder?> FindSentFolderAsync(ImapClient imap, CancellationToken ct) => FindFolderAsync(imap, SpecialFolder.Sent, SentNames, ct);

    private static async Task<IMailFolder?> FindFolderAsync(ImapClient imap, SpecialFolder special, string[] names, CancellationToken ct)
    {
        if (imap.GetFolder(special) is { } marked)
        {
            return marked;
        }

        foreach (var space in imap.PersonalNamespaces)
        {
            var folders = await imap.GetFoldersAsync(space, cancellationToken: ct);
            if (names.Select(name => folders.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)))
                    .FirstOrDefault(f => f is not null) is { } named)
            {
                return named;
            }
        }

        return null;
    }

    private static Task<IMailFolder?> FindFolderAsync(ImapClient imap, MailFolderKind kind, CancellationToken ct) => kind switch
    {
        MailFolderKind.Inbox => Task.FromResult<IMailFolder?>(imap.Inbox),
        MailFolderKind.Sent => FindSentFolderAsync(imap, ct),
        _ => FindFolderAsync(imap, SpecialFolder.Junk, SpamNames, ct),
    };

    // Saying goodbye is polite, but what was asked for is already done.
    private static async Task LeaveAsync(IMailService client)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await client.DisconnectAsync(true, timeout.Token);
        }
        catch (Exception)
        {
            // Closed when disposed.
        }
    }

    /// <summary>Plain text only. No other header says who or what sent it, and nothing in it can be used for tracking.</summary>
    private static MimeMessage Build(OutgoingEmail email)
    {
        var body = new TextPart("plain") { ContentTransferEncoding = ContentEncoding.QuotedPrintable };

        // Ends with a line break of its own: without one the encoding adds a "=" that some mail programs show.
        body.SetText(Encoding.UTF8, email.Text.ReplaceLineEndings("\r\n") + "\r\n");

        var message = new MimeMessage { Subject = email.Subject, Date = new DateTimeOffset(email.DateUtc), MessageId = email.MessageId, Body = body };
        if (email.InReplyTo is { } answered)
        {
            message.InReplyTo = answered;
            message.References.AddRange(email.References);
        }

        message.From.Add(new MailboxAddress(Encoding.UTF8, email.FromName, email.FromAddress));
        message.To.Add(new MailboxAddress(Encoding.UTF8, email.ToName, email.ToAddress));
        return message;
    }

    private static (MailProblem Problem, int? Code) Explain(Exception exception, MailProblem otherwise = MailProblem.CannotConnect) => exception switch
    {
        MailProblemException known => (known.Problem, null),
        AuthenticationException { InnerException: SmtpCommandException reply } => (Refusal(reply, MailProblem.WrongPassword), (int)reply.StatusCode),
        AuthenticationException or ImapCommandException => (MailProblem.WrongPassword, null),

        // The server has no sign-in, or none we know.
        NotSupportedException => (MailProblem.WrongPassword, null),
        SmtpCommandException reply => (Refusal(reply, reply.ErrorCode switch
        {
            SmtpErrorCode.SenderNotAccepted => MailProblem.SenderRefused,
            SmtpErrorCode.RecipientNotAccepted => MailProblem.RecipientRefused,
            SmtpErrorCode.MessageNotAccepted => MailProblem.MessageRefused,
            _ => otherwise == MailProblem.ConnectionLost ? MailProblem.MessageRefused : otherwise,
        }), (int)reply.StatusCode),
        _ => (otherwise, null),
    };

    // 4xx means "not now", whatever it is about.
    private static MailProblem Refusal(SmtpCommandException reply, MailProblem meaning) =>
        (int)reply.StatusCode is >= 400 and < 500 ? MailProblem.TryLater : meaning;

    private sealed class MailProblemException(MailProblem problem, Exception? inner = null) : Exception(problem.ToString(), inner)
    {
        public MailProblem Problem { get; } = problem;
    }

    /// <summary>Remembers how far the message got, which decides between "not sent" and "nobody knows".</summary>
    private sealed class TrackedRequest(MimeMessage message, MailboxAddress sender, IEnumerable<MailboxAddress> recipients)
        : SmtpSendRequest(message, sender, recipients)
    {
        public bool HandedOver { get; private set; }

        public bool Accepted { get; private set; }

        public override void OnStarted(IMailTransport transport) => HandedOver = true;

        public override void OnCompleted(IMailTransport transport, SendResult result) => Accepted = true;
    }
}

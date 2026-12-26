using System.Collections.Concurrent;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Infrastructure.DevFakes;

/// <summary>
/// A made-up mail server for development and the end-to-end tests: no network, nothing is sent. Debug builds only. It
/// misbehaves on request: the password "wrong password"; an incoming server named "closed…" or "nosent…"; "[mail refused]",
/// "[mail lost]" (only the first time for the same text) or "[mail no copy]" in the message. What comes back: <see cref="FakeMailbox"/>.
/// </summary>
public sealed class FakeMailClient : IMailClient
{
    private readonly ConcurrentDictionary<string, bool> _lost = new();
    private readonly ConcurrentDictionary<string, FakeMailbox> _mailboxes = new(StringComparer.OrdinalIgnoreCase);

    public async Task<MailProblem?> ReadAsync(MailServer server, Func<IMailReader, CancellationToken, Task> work, CancellationToken cancellationToken)
    {
        if (Password(server).Problem is { } problem)
        {
            return problem;
        }

        if (server.ImapHost?.StartsWith("closed", StringComparison.OrdinalIgnoreCase) != false)
        {
            return MailProblem.CannotConnect;
        }

        await work(Mailbox(server).Open(), cancellationToken);
        return null;
    }

    public Task<MailCheck> CheckAsync(MailServer server, CancellationToken cancellationToken)
    {
        var password = Password(server);
        if (server.ImapHost is not { } imap)
        {
            return Task.FromResult(new MailCheck(password, null, null));
        }

        return Task.FromResult(imap.StartsWith("closed", StringComparison.OrdinalIgnoreCase)
            ? new MailCheck(password, new MailPartCheck(MailProblem.CannotConnect), null)
            : new MailCheck(password, password with { ReplyCode = null }, password.Problem is null ? !imap.StartsWith("nosent", StringComparison.OrdinalIgnoreCase) : null));
    }

    public async Task<MailSendResult> SendAsync(MailServer server, OutgoingEmail email)
    {
        // Long enough for a second click to arrive while the first is still on its way.
        await Task.Delay(400);
        if (Password(server) is { Problem: { } problem } part)
        {
            return new(MailOutcome.NotSent, problem, part.ReplyCode);
        }

        if (email.Text.Contains("[mail refused]", StringComparison.Ordinal))
        {
            return new(MailOutcome.NotSent, MailProblem.RecipientRefused, 550);
        }

        if (email.Text.Contains("[mail lost]", StringComparison.Ordinal) && _lost.TryAdd(email.Text, true))
        {
            return new(MailOutcome.Unknown);
        }

        Mailbox(server).Sent(email);
        return new(MailOutcome.Accepted);
    }

    public Task<bool> SaveCopyAsync(MailServer server, OutgoingEmail email) =>
        Task.FromResult(!email.Text.Contains("[mail no copy]", StringComparison.Ordinal));

    private FakeMailbox Mailbox(MailServer server) => _mailboxes.GetOrAdd(server.Username, _ => new FakeMailbox());

    private static MailPartCheck Password(MailServer server) =>
        server.Password == "wrong password" ? new(MailProblem.WrongPassword, 535) : new(null);
}

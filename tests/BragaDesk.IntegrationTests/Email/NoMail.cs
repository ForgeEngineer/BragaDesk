using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;

namespace BragaDesk.IntegrationTests.Email;

/// <summary>What every test gets unless it brings its own servers: nothing may try to reach a mail server.</summary>
public sealed class NoMail : IMailClient
{
    public Task<MailCheck> CheckAsync(MailServer server, CancellationToken cancellationToken) => throw new InvalidOperationException("No mail in this test.");

    public Task<MailSendResult> SendAsync(MailServer server, OutgoingEmail email) => throw new InvalidOperationException("No mail in this test.");

    public Task<MailProblem?> ReadAsync(MailServer server, Func<IMailReader, CancellationToken, Task> work, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No mail in this test.");

    public Task<bool> SaveCopyAsync(MailServer server, OutgoingEmail email) => throw new InvalidOperationException("No mail in this test.");
}

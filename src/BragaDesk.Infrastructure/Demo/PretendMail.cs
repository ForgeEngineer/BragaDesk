using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Email;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Identity;
using BragaDesk.Infrastructure.Persistence;

namespace BragaDesk.Infrastructure.Demo;

/// <summary>The mail of the demo: every message is "accepted", and nothing leaves this computer. It opens no connection at all.</summary>
public sealed class PretendMailClient : IMailClient
{
    public Task<MailCheck> CheckAsync(MailServer server, CancellationToken cancellationToken) =>
        Task.FromResult(new MailCheck(new MailPartCheck(null), null, null));

    public Task<MailSendResult> SendAsync(MailServer server, OutgoingEmail email) => Task.FromResult(new MailSendResult(MailOutcome.Accepted));

    public Task<bool> SaveCopyAsync(MailServer server, OutgoingEmail email) => Task.FromResult(true);

    public Task<MailProblem?> ReadAsync(MailServer server, Func<IMailReader, CancellationToken, Task> work, CancellationToken cancellationToken) =>
        Task.FromResult<MailProblem?>(null);
}

/// <summary>There are no passwords in the demo, so there is nothing to protect. It never keeps what it is given.</summary>
public sealed class DemoMailVault : IMailPasswordVault
{
    public const string NoPassword = "demo";

    public MailVaultState State => MailVaultState.Ready;

    public string Protect(Guid userId, string password) => NoPassword;

    public string? Unprotect(Guid userId, string protectedPassword) => NoPassword;
}

/// <summary>Everybody in the demo has a pretend mailbox, so that writing a message works like with a real one.</summary>
public sealed class DemoUserSetup(AppDbContext db) : INewUserSetup
{
    private const string NoServer = "mail.demo.example";

    public Task PrepareAsync(AppUser user, CancellationToken cancellationToken)
    {
        db.Mailboxes.Add(MailboxOf(user)); // saved together with whatever the caller saves next
        return Task.CompletedTask;
    }

    public static Mailbox MailboxOf(AppUser user)
    {
        // What somebody typed may be fine for signing in and still not fit into the header of an email.
        var name = HeaderText.HasBreak(user.Name) ? "Demo" : user.Name;
        var address = HeaderText.IsAddress(user.Email!) ? user.Email! : "you@demo.example";
        var mailbox = Mailbox.Create(user.AccountId, user.Id);
        mailbox.Update(name, address, address, NoServer, MailServers.SmtpTls, null, null, saveCopy: false, AccountDefaults.DailyEmailLimit);
        mailbox.SetPassword(DemoMailVault.NoPassword);
        return mailbox;
    }
}

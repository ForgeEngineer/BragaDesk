using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Features.AccountSettings;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Email;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Email;

public enum MailboxState
{
    /// <summary>No password saved: emails open in the user's own mail app, as before.</summary>
    NotConnected = 1,
    Connected = 2,

    /// <summary>There is one, but it can't be decrypted: it must be typed again.</summary>
    PasswordNeeded = 3,

    /// <summary>No folder for the encryption keys in the configuration, or this computer can't lock them.</summary>
    NotSetUp = 4,
}

public sealed record MailboxLimits(SettingRange DailyLimit, IReadOnlyList<int> SmtpPorts, IReadOnlyList<int> ImapPorts)
{
    public static MailboxLimits Current { get; } = new(
        new(AccountDefaults.DailyEmailLimit, AccountDefaults.DailyEmailLimitMin, AccountDefaults.DailyEmailLimitMax),
        MailServers.SmtpPorts,
        MailServers.ImapPorts);
}

/// <summary>The user's mailbox. There is no field for the password: it never leaves the server.</summary>
/// <param name="Settings">Null until there are any.</param>
/// <param name="Message">What the user has to do, when it can't be used; else null.</param>
public sealed record MailboxDto(MailboxState State, string? Message, MailboxSettingsDto? Settings, int SentToday, int DailyLimit, MailboxLimits Limits)
{
    /// <summary>Connected and with an incoming server: replies are looked for.</summary>
    public bool ReadsReplies { get; init; }

    public DateTime? LastCheckedUtc { get; init; }

    /// <summary>Why the last check did not work, in plain words; null when it did.</summary>
    public string? CheckProblem { get; init; }

    /// <summary>How many messages from the mailbox are saved here: asked about when disconnecting.</summary>
    public int SavedMessages { get; init; }
}

public sealed record MailboxSettingsDto(
    string FromName, string EmailAddress, string Username, string SmtpHost, int SmtpPort, string? ImapHost, int? ImapPort, bool SaveCopy);

/// <summary>The signed-in user's own mailbox: nobody else's can be asked for.</summary>
public sealed class UserMailbox(ITenantContext tenant, IEmailStore store, IReplyStore replies, IAccountRepository accounts, IMailPasswordVault vault, IClock clock)
{
    public async Task<Result<MailboxDto>> ReadAsync(CancellationToken ct)
    {
        if (tenant.AccountId is not { } accountId || tenant.UserId is not { } userId
            || await accounts.GetTimeZoneIdAsync(accountId, ct) is not { } zone)
        {
            return CrmErrors.NoAccount;
        }

        var mailbox = await store.GetMailboxAsync(userId, ct);
        var state = StateOf(mailbox);
        return new MailboxDto(
            state,
            state switch
            {
                MailboxState.PasswordNeeded => EmailErrors.PasswordNeeded.Message,
                MailboxState.NotSetUp => EmailErrors.Of(vault.State).Message,
                _ => null,
            },
            mailbox is null
                ? null
                : new(mailbox.FromName, mailbox.EmailAddress, mailbox.Username, mailbox.SmtpHost, mailbox.SmtpPort, mailbox.ImapHost, mailbox.ImapPort, mailbox.SaveCopy),
            await store.CountSinceAsync(userId, EmailRules.LimitCountsFrom(clock.UtcNow, zone), ct),
            mailbox?.DailyLimit ?? AccountDefaults.DailyEmailLimit,
            MailboxLimits.Current)
        {
            ReadsReplies = state == MailboxState.Connected && mailbox!.ReadsReplies,
            LastCheckedUtc = mailbox?.LastCheckedUtc,
            CheckProblem = mailbox?.CheckProblem is { } problem ? MailProblemWords.Of(problem) : null,
            SavedMessages = await replies.CountSavedAsync(userId, ct),
        };
    }

    /// <summary>The mailbox and how to sign in to it, or why it can't be used.</summary>
    public async Task<Result<(Mailbox Mailbox, MailServer Server)>> OpenAsync(CancellationToken ct)
    {
        var mailbox = tenant.UserId is { } userId ? await store.GetMailboxAsync(userId, ct) : null;
        if (vault.State != MailVaultState.Ready)
        {
            return EmailErrors.Of(vault.State);
        }

        if (mailbox?.ProtectedPassword is null)
        {
            return EmailErrors.NotConnected;
        }

        return vault.Unprotect(mailbox.UserId, mailbox.ProtectedPassword) is { } password
            ? (mailbox, new MailServer(mailbox.SmtpHost, mailbox.SmtpPort, mailbox.ImapHost, mailbox.ImapPort, mailbox.Username, password))
            : EmailErrors.PasswordNeeded;
    }

    /// <summary>What the user already sent, or is sending, with this key.</summary>
    public async Task<SentEmail?> FindByKeyAsync(Guid key, CancellationToken ct) =>
        tenant.UserId is { } userId ? await store.FindByKeyAsync(userId, key, ct) : null;

    private MailboxState StateOf(Mailbox? mailbox) =>
        vault.State != MailVaultState.Ready ? MailboxState.NotSetUp
        : mailbox?.ProtectedPassword is not { } saved ? MailboxState.NotConnected
        : vault.Unprotect(mailbox.UserId, saved) is null ? MailboxState.PasswordNeeded
        : MailboxState.Connected;
}

// ---- Read ---------------------------------------------------------------------------------------------------------

[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetMailboxQuery : IRequest<Result<MailboxDto>>;

public sealed class GetMailboxQueryHandler(UserMailbox mailbox) : IRequestHandler<GetMailboxQuery, Result<MailboxDto>>
{
    public Task<Result<MailboxDto>> Handle(GetMailboxQuery request, CancellationToken cancellationToken) => mailbox.ReadAsync(cancellationToken);
}

/// <summary>The usual servers for an address, to start from. Looks nothing up on the internet.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
[NotInDemo(NotInDemoAttribute.NoMailbox)]
public sealed record SuggestMailServersQuery(string? Email) : IRequest<Result<SuggestedMailServers>>;

public sealed class SuggestMailServersQueryHandler : IRequestHandler<SuggestMailServersQuery, Result<SuggestedMailServers>>
{
    public Task<Result<SuggestedMailServers>> Handle(SuggestMailServersQuery request, CancellationToken cancellationToken) =>
        Task.FromResult<Result<SuggestedMailServers>>(MailServers.Suggest(request.Email) is { } found
            ? found
            : Error.Validation(new Dictionary<string, string[]> { ["email"] = ["Write a complete email address first."] }));
}

// ---- Connect ------------------------------------------------------------------------------------------------------

/// <summary>
/// Saves the mailbox. Without a password the saved one stays, but only for the same username and servers: it is never sent to a
/// server it was not typed for.
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
[NotInDemo(NotInDemoAttribute.NoMailbox)]
public sealed record SaveMailboxCommand(
    string? FromName,
    string? EmailAddress,
    string? Username,
    string? Password,
    string? SmtpHost,
    int SmtpPort,
    string? ImapHost,
    int? ImapPort,
    bool SaveCopy,
    int DailyLimit) : IRequest<Result<MailboxDto>>, IMutatingCommand
{
    /// <summary>Holds a password, so it never says what is in it.</summary>
    public override string ToString() => nameof(SaveMailboxCommand);
}

public sealed class SaveMailboxCommandValidator : AbstractValidator<SaveMailboxCommand>
{
    private const string NoBreaks = "This has a hidden line break. Type it again.";
    private const string ServerName = "Write a server name such as mail.example.com.";

    public SaveMailboxCommandValidator(MailSafety safety)
    {
        RuleFor(m => m.FromName).Cascade(CascadeMode.Stop)
            .RequiredText(FieldLengths.Name)
            .Must(v => !HeaderText.HasBreak(v)).WithMessage(NoBreaks);
        RuleFor(m => m.EmailAddress).Cascade(CascadeMode.Stop)
            .RequiredText(FieldLengths.Email)
            .Must(v => !HeaderText.HasBreak(v)).WithMessage(NoBreaks)
            .Must(v => HeaderText.IsAddress(v!.Trim())).WithMessage("Write a complete email address.");
        RuleFor(m => m.Username).Cascade(CascadeMode.Stop)
            .RequiredText(Mailbox.UsernameMaxLength)
            .Must(v => !HeaderText.HasBreak(v)).WithMessage(NoBreaks);
        RuleFor(m => m.Password).Cascade(CascadeMode.Stop)
            .Must(v => v is null || v.Length <= Mailbox.PasswordMaxLength).WithMessage($"At most {Mailbox.PasswordMaxLength} characters.")
            .Must(v => !HeaderText.HasBreak(v)).WithMessage(NoBreaks);
        RuleFor(m => m.SmtpHost).Must(v => IsServer(v, safety)).WithMessage(ServerName);
        RuleFor(m => m.SmtpPort).Must(p => IsPort(p, MailServers.SmtpPorts, safety)).WithMessage(Ports(MailServers.SmtpPorts));
        RuleFor(m => m.ImapHost).Must(v => string.IsNullOrWhiteSpace(v) || IsServer(v, safety)).WithMessage(ServerName);
        RuleFor(m => m.ImapPort)
            .Must(p => p is { } port && IsPort(port, MailServers.ImapPorts, safety)).WithMessage(Ports(MailServers.ImapPorts))
            .When(m => !string.IsNullOrWhiteSpace(m.ImapHost));
        RuleFor(m => m.DailyLimit).InclusiveBetween(AccountDefaults.DailyEmailLimitMin, AccountDefaults.DailyEmailLimitMax)
            .WithMessage($"Write a whole number from {AccountDefaults.DailyEmailLimitMin} to {AccountDefaults.DailyEmailLimitMax}.");
    }

    // Development may use a server on this computer. Everywhere the name is checked again when connecting, by where it leads.
    private static bool IsServer(string? host, MailSafety safety) =>
        MailServers.IsServerName(host?.Trim())
        || (safety.AllowPrivateServers && !string.IsNullOrWhiteSpace(host) && Uri.CheckHostName(host.Trim()) != UriHostNameType.Unknown);

    private static bool IsPort(int port, IReadOnlyList<int> standard, MailSafety safety) =>
        standard.Contains(port) || (safety.AllowPrivateServers && port is >= 1 and <= 65535);

    private static string Ports(IReadOnlyList<int> ports) => $"The port must be {string.Join(" or ", ports)}.";
}

public sealed class SaveMailboxCommandHandler(ITenantContext tenant, IEmailStore store, IReplyStore replies, IMailPasswordVault vault, UserMailbox mailboxes, IUnitOfWork uow)
    : IRequestHandler<SaveMailboxCommand, Result<MailboxDto>>
{
    public async Task<Result<MailboxDto>> Handle(SaveMailboxCommand request, CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId || tenant.UserId is not { } userId)
        {
            return CrmErrors.NoAccount;
        }

        if (vault.State != MailVaultState.Ready)
        {
            return EmailErrors.Of(vault.State);
        }

        var mailbox = await store.GetMailboxAsync(userId, cancellationToken);
        var (user, smtp, imap) = (request.Username!.Trim(), request.SmtpHost!.Trim(), request.ImapHost?.Trim());
        if (string.IsNullOrEmpty(request.Password)
            && (mailbox is null
                || !mailbox.IsPasswordFor(user, smtp, request.SmtpPort, imap, request.ImapPort)
                || vault.Unprotect(userId, mailbox.ProtectedPassword!) is null))
        {
            return Error.Validation(new Dictionary<string, string[]>
            {
                ["password"] = [mailbox?.ProtectedPassword is null ? "Write the password." : "Type the password again: it is only kept for the same username and servers."],
            });
        }

        if (mailbox is null)
        {
            mailbox = Mailbox.Create(accountId, userId);
            store.AddMailbox(mailbox);
        }

        if (!mailbox.IsSameIncoming(user, string.IsNullOrEmpty(imap) ? null : imap))
        {
            // Another mailbox has other numbers. What was saved from the old one stays.
            await replies.ForgetPositionsAsync(mailbox.Id, cancellationToken);
        }

        mailbox.Update(
            request.FromName!, request.EmailAddress!, user, smtp, request.SmtpPort, imap, request.ImapPort, request.SaveCopy, request.DailyLimit);
        if (!string.IsNullOrEmpty(request.Password))
        {
            mailbox.SetPassword(vault.Protect(userId, request.Password));
        }

        await uow.SaveChangesAsync(cancellationToken);
        return await mailboxes.ReadAsync(cancellationToken);
    }
}

/// <summary>
/// Deletes the saved password, which also stops the reading. The other settings stay, for connecting again.
/// </summary>
/// <param name="DeleteMessages">Also what the saved messages from the mailbox say. The timeline keeps that there was one.</param>
[RequiresModule(AccountModules.CustomerManagement)]
[NotInDemo(NotInDemoAttribute.NoMailbox)]
public sealed record DisconnectMailboxCommand(bool DeleteMessages = false) : IRequest<Result<MailboxDto>>, IMutatingCommand;

public sealed class DisconnectMailboxCommandHandler(ITenantContext tenant, IEmailStore store, IReplyStore replies, IClock clock, UserMailbox mailboxes, IUnitOfWork uow)
    : IRequestHandler<DisconnectMailboxCommand, Result<MailboxDto>>
{
    public async Task<Result<MailboxDto>> Handle(DisconnectMailboxCommand request, CancellationToken cancellationToken)
    {
        // Both or nothing: a server that stops in between must not leave the messages of a mailbox that is gone.
        return await uow.InTransactionAsync(async () =>
        {
            if (tenant.UserId is { } userId && await store.GetMailboxAsync(userId, cancellationToken) is { } mailbox)
            {
                // First of all: this waits for a check that is saving, and one that comes later saves nothing more.
                mailbox.Disconnect();
                await uow.SaveChangesAsync(cancellationToken);
                if (request.DeleteMessages)
                {
                    await replies.EraseAllAsync(userId, clock.UtcNow, cancellationToken);
                }
            }

            return await mailboxes.ReadAsync(cancellationToken);
        }, cancellationToken);
    }
}

// ---- Test ---------------------------------------------------------------------------------------------------------

/// <param name="Works">Null: not checked, because there is nothing to check.</param>
public sealed record MailboxCheckPart(string Name, bool? Works, string Message);

/// <summary>Each part on its own, in plain words.</summary>
public sealed record MailboxCheckDto(MailboxCheckPart Sending, MailboxCheckPart Incoming, MailboxCheckPart SentFolder);

/// <summary>"Test connection": signs in to the saved servers. Sends nothing.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
[NotInDemo(NotInDemoAttribute.NoMailbox)]
public sealed record TestMailboxCommand : IRequest<Result<MailboxCheckDto>>, IMutatingCommand;

public sealed class TestMailboxCommandHandler(UserMailbox mailboxes, IMailClient mail) : IRequestHandler<TestMailboxCommand, Result<MailboxCheckDto>>
{
    public async Task<Result<MailboxCheckDto>> Handle(TestMailboxCommand request, CancellationToken cancellationToken)
    {
        var opened = await mailboxes.OpenAsync(cancellationToken);
        if (opened.IsFailure)
        {
            return opened.Error!;
        }

        var check = await mail.CheckAsync(opened.Value.Server, cancellationToken);
        var saves = opened.Value.Mailbox.SaveCopy;
        return new MailboxCheckDto(
            new("Sending", check.Sending.Problem is null, Words(check.Sending) ?? "You can send. The sign-in works."),
            check.Incoming is { } incoming
                ? new("Incoming mail", incoming.Problem is null, Words(incoming) ?? "Available. The sign-in works.")
                : new("Incoming mail", null, "Not set up. You can still send; there is just no copy in your Sent folder."),
            new("Sent folder", check.SentFolderFound, check.SentFolderFound switch
            {
                true when saves => "Found. A copy of what you send goes there.",
                true => "Found. Copies are turned off.",
                false => "Not found, so what you send can't be copied there. It is still sent.",
                null => "Not checked: that needs incoming mail.",
            }));
    }

    private static string? Words(MailPartCheck part) => part.Problem is { } problem ? MailProblemWords.Of(problem, part.ReplyCode) : null;
}

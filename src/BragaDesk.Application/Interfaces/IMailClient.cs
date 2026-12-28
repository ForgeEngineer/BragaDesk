using BragaDesk.Domain.Email;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Application.Interfaces;

/// <summary>Where a mailbox lives and how to sign in to it. Never logged: its text form names nothing.</summary>
public sealed class MailServer(string smtpHost, int smtpPort, string? imapHost, int? imapPort, string username, string password)
{
    public string SmtpHost { get; } = smtpHost;
    public int SmtpPort { get; } = smtpPort;
    public string? ImapHost { get; } = imapHost;
    public int? ImapPort { get; } = imapPort;
    public string Username { get; } = username;
    public string Password { get; } = password;

    public override string ToString() => nameof(MailServer);
}

/// <summary>One plain-text message to one person. Never logged either.</summary>
/// <param name="id">The only thing about it that may be logged.</param>
public sealed class OutgoingEmail(
    Guid id, string fromName, string fromAddress, string toName, string toAddress, string subject, string text, string messageId, DateTime dateUtc,
    string? inReplyTo = null, IReadOnlyList<string>? references = null)
{
    public Guid Id { get; } = id;
    public string FromName { get; } = fromName;
    public string FromAddress { get; } = fromAddress;
    public string ToName { get; } = toName;
    public string ToAddress { get; } = toAddress;
    public string Subject { get; } = subject;
    public string Text { get; } = text;
    public string MessageId { get; } = messageId;
    public DateTime DateUtc { get; } = dateUtc;

    /// <summary>The message it answers, so that it stays in the same conversation for them.</summary>
    public string? InReplyTo { get; } = inReplyTo;

    public IReadOnlyList<string> References { get; } = references ?? [];

    public override string ToString() => nameof(OutgoingEmail);
}

public enum MailOutcome
{
    /// <summary>The server took the message.</summary>
    Accepted = 1,

    /// <summary>It certainly did not.</summary>
    NotSent = 2,

    /// <summary>The connection was lost after the message was handed over.</summary>
    Unknown = 3,
}

public sealed record MailSendResult(MailOutcome Outcome, MailProblem? Problem = null, int? ReplyCode = null);

/// <param name="Problem">Null: it works.</param>
public sealed record MailPartCheck(MailProblem? Problem, int? ReplyCode = null);

/// <param name="Incoming">Null when the mailbox has no incoming server.</param>
/// <param name="SentFolderFound">Null when it could not be looked for.</param>
public sealed record MailCheck(MailPartCheck Sending, MailPartCheck? Incoming, bool? SentFolderFound);

/// <summary>
/// Talks to the user's own mail servers, always encrypted and with the normal certificate checks. Never retries and never
/// throws for a mail problem.
/// </summary>
public interface IMailClient
{
    /// <summary>Signs in to each server and looks for the Sent folder. Sends nothing.</summary>
    Task<MailCheck> CheckAsync(MailServer server, CancellationToken cancellationToken);

    /// <summary>Not cancellable by the caller: a message that is on its way must end with an answer.</summary>
    Task<MailSendResult> SendAsync(MailServer server, OutgoingEmail email);

    /// <summary>Puts a copy in the Sent folder. False when that did not work.</summary>
    Task<bool> SaveCopyAsync(MailServer server, OutgoingEmail email);

    /// <summary>
    /// Signs in to the incoming server and lets <paramref name="work"/> read. Nothing in the mailbox can change: folders are
    /// opened read-only. Null: all of it worked. Only mail problems are returned; anything else that goes wrong in the work is thrown.
    /// </summary>
    Task<MailProblem?> ReadAsync(MailServer server, Func<IMailReader, CancellationToken, Task> work, CancellationToken cancellationToken);
}

/// <param name="LastUid">The highest number given out so far; 0 when the server doesn't say.</param>
public sealed record MailFolderState(long UidValidity, long LastUid);

/// <param name="ArrivedUtc">By the mail server's clock, not by what the message claims.</param>
public sealed record FoundMail(long Uid, DateTime ArrivedUtc, MailHeaders Headers);

/// <summary>Reads one mailbox. There is deliberately nothing here that could write.</summary>
public interface IMailReader
{
    /// <summary>Opens a folder read-only; the other methods are about it. Null when the mailbox has no such folder.</summary>
    Task<MailFolderState?> OpenAsync(MailFolderKind folder, CancellationToken cancellationToken);

    /// <summary>The numbers after <paramref name="afterUid"/>, lowest first; with a date, only what arrived since that day.</summary>
    Task<IReadOnlyList<long>> FindAsync(long afterUid, DateTime? sinceUtc, CancellationToken cancellationToken);

    /// <summary>The headers only, lowest number first.</summary>
    Task<IReadOnlyList<FoundMail>> ReadHeadersAsync(IReadOnlyList<long> uids, CancellationToken cancellationToken);

    /// <summary>The text, up to a limit. Attached files are never downloaded.</summary>
    Task<MailText> ReadTextAsync(long uid, CancellationToken cancellationToken);

    /// <summary>The machine-readable part of a delivery report; null when there is none.</summary>
    Task<DeliveryReport?> ReadReportAsync(long uid, CancellationToken cancellationToken);
}

public enum MailVaultState
{
    Ready = 1,

    /// <summary>No folder for the keys is configured.</summary>
    NoFolder = 2,

    /// <summary>There is one, but on this computer the keys can't be saved in it, or not locked.</summary>
    CantProtect = 3,
}

/// <summary>Encrypts mailbox passwords. What it returns is worth nothing without the keys, which are kept outside the database.</summary>
public interface IMailPasswordVault
{
    /// <summary>Anything but Ready: no mailbox can be connected.</summary>
    MailVaultState State { get; }

    string Protect(Guid userId, string password);

    /// <summary>Null when it can't be decrypted (the keys are gone, or it belongs to another user).</summary>
    string? Unprotect(Guid userId, string protectedPassword);
}

/// <param name="AllowPrivateServers">Development only: mail servers on this computer or network, on any port.</param>
public sealed record MailSafety(bool AllowPrivateServers);

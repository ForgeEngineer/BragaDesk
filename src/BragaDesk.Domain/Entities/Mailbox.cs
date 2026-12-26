using BragaDesk.Domain.Common;
using BragaDesk.Domain.Email;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Domain.Entities;

/// <summary>
/// A user's own mailbox, one each: the app sends their messages through it. Holds the password only encrypted;
/// <see cref="Disconnect"/> removes it and keeps the rest, so connecting again is quick. Not user content, so no soft delete.
/// </summary>
public sealed class Mailbox : BaseEntity, IAccountOwned
{
    public const int UsernameMaxLength = 254;
    public const int PasswordMaxLength = 500;
    public const int ProtectedPasswordMaxLength = 4000;

    private Mailbox()
    {
        FromName = EmailAddress = Username = SmtpHost = string.Empty;
    }

    public Guid AccountId { get; private set; }

    public Guid UserId { get; private set; }

    /// <summary>The name people see.</summary>
    public string FromName { get; private set; }

    public string EmailAddress { get; private set; }

    public string Username { get; private set; }

    /// <summary>Encrypted. Null: not connected.</summary>
    public string? ProtectedPassword { get; private set; }

    public string SmtpHost { get; private set; }

    public int SmtpPort { get; private set; }

    /// <summary>Incoming mail; null when the user has none.</summary>
    public string? ImapHost { get; private set; }

    public int? ImapPort { get; private set; }

    /// <summary>Put a copy of what is sent in the Sent folder. Off for servers that do it themselves.</summary>
    public bool SaveCopy { get; private set; }

    /// <summary>The most emails this user sends in a day of the account's calendar.</summary>
    public int DailyLimit { get; private set; }

    /// <summary>When its messages were last read to the end.</summary>
    public DateTime? LastCheckedUtc { get; private set; }

    /// <summary>Why the last check did not work; null when it did.</summary>
    public MailProblem? CheckProblem { get; private set; }

    /// <summary>Connected, and with an incoming server: its replies are read.</summary>
    public bool ReadsReplies => ProtectedPassword is not null && ImapHost is not null;

    public void Checked(DateTime utcNow, MailProblem? problem)
    {
        CheckProblem = problem;
        if (problem is null)
        {
            LastCheckedUtc = Guard.Utc(utcNow, nameof(utcNow));
        }
    }

    /// <summary>Other incoming mail than before: nothing that was remembered about reading it counts any more.</summary>
    public bool IsSameIncoming(string username, string? imapHost) =>
        string.Equals(Username, username, StringComparison.Ordinal) && Same(ImapHost, imapHost);

    public static Mailbox Create(Guid accountId, Guid userId) => new()
    {
        AccountId = Guard.NotEmpty(accountId, nameof(AccountId)),
        UserId = Guard.NotEmpty(userId, nameof(UserId)),
        DailyLimit = AccountDefaults.DailyEmailLimit,
    };

    /// <summary>All values are checked before any is applied. Names and addresses go into email headers: no line breaks.</summary>
    public void Update(
        string fromName, string emailAddress, string username, string smtpHost, int smtpPort, string? imapHost, int? imapPort, bool saveCopy, int dailyLimit)
    {
        var name = Guard.Text(fromName, nameof(FromName), FieldLengths.Name);
        var address = Guard.Text(emailAddress, nameof(EmailAddress), FieldLengths.Email);
        var user = Guard.Text(username, nameof(Username), UsernameMaxLength);
        if (HeaderText.HasBreak(name) || HeaderText.HasBreak(user) || !HeaderText.IsAddress(address))
        {
            throw new DomainException("The name, address or username can't be used in an email.");
        }

        var smtp = Guard.Text(smtpHost, nameof(SmtpHost), MailServers.HostMaxLength);
        var port = Guard.Range(smtpPort, nameof(SmtpPort), 1, 65535);
        var imap = Guard.OptionalText(imapHost, nameof(ImapHost), MailServers.HostMaxLength);
        int? incoming = imap is null ? null : Guard.Range(imapPort ?? MailServers.ImapTls, nameof(ImapPort), 1, 65535);
        var limit = Guard.Range(dailyLimit, nameof(DailyLimit), AccountDefaults.DailyEmailLimitMin, AccountDefaults.DailyEmailLimitMax);

        (FromName, EmailAddress, Username, SmtpHost, SmtpPort, ImapHost, ImapPort, SaveCopy, DailyLimit) =
            (name, address, user, smtp, port, imap, incoming, saveCopy, limit);
    }

    /// <summary>
    /// Whether the saved password belongs to these settings. It is only ever given to the servers it was typed for: anything
    /// else asks for it again.
    /// </summary>
    public bool IsPasswordFor(string username, string smtpHost, int smtpPort, string? imapHost, int? imapPort) =>
        ProtectedPassword is not null
        && string.Equals(Username, username, StringComparison.Ordinal)
        && Same(SmtpHost, smtpHost) && SmtpPort == smtpPort
        && (string.IsNullOrWhiteSpace(imapHost) || (Same(ImapHost, imapHost) && ImapPort == imapPort));

    public void SetPassword(string protectedPassword) =>
        ProtectedPassword = Guard.Text(protectedPassword, nameof(ProtectedPassword), ProtectedPasswordMaxLength);

    public void Disconnect() => ProtectedPassword = null;

    private static bool Same(string? a, string? b) => string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);
}

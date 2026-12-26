namespace BragaDesk.Domain.Enums;

public enum EmailKind
{
    /// <summary>To a customer, from "Write message".</summary>
    Message = 1,

    /// <summary>"Send me a test email", to the user's own address.</summary>
    Test = 2,
}

public enum EmailStatus
{
    /// <summary>Saved, and on its way to the mail server.</summary>
    Sending = 1,
    Sent = 2,

    /// <summary>Certainly not sent.</summary>
    Failed = 3,

    /// <summary>The connection was lost after the message was handed over. Only the user can say what happened; it is never retried.</summary>
    Unknown = 4,
}

/// <summary>The copy in the mailbox's own Sent folder.</summary>
public enum SentCopy
{
    NotWanted = 1,
    Saved = 2,
    Failed = 3,
}

/// <summary>Why the mail server could not be used, or did not take a message. Stored and logged; the words are in <c>MailProblemWords</c>.</summary>
public enum MailProblem
{
    WrongPassword = 1,
    ServerNotFound = 2,
    CannotConnect = 3,
    NotEncrypted = 4,
    BadCertificate = 5,

    /// <summary>The server's address is inside a private network.</summary>
    AddressNotAllowed = 6,
    SenderRefused = 7,
    RecipientRefused = 8,
    MessageRefused = 9,

    /// <summary>The server said "not now".</summary>
    TryLater = 10,

    /// <summary>Lost before the message was handed over, so it was not sent.</summary>
    ConnectionLost = 11,

    /// <summary>The outcome was unknown, and the user said it was not sent.</summary>
    UserSaidNotSent = 12,

    /// <summary>Reading the mailbox ended in the middle.</summary>
    ReadingStopped = 13,
}

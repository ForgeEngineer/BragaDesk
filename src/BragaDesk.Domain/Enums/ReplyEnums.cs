namespace BragaDesk.Domain.Enums;

/// <summary>The folders that are looked at. Always read-only.</summary>
public enum MailFolderKind
{
    Inbox = 1,
    Sent = 2,

    /// <summary>Only for answers to our own messages.</summary>
    Spam = 3,
}

/// <summary>What a message found in the mailbox is.</summary>
public enum MailKind
{
    /// <summary>Someone wrote to us.</summary>
    Reply = 1,

    /// <summary>Out of office and the like: shown, but it is not contact.</summary>
    Automatic = 2,

    /// <summary>One of our emails could not be delivered, for good.</summary>
    Undelivered = 3,

    /// <summary>The user wrote it, in another mail program.</summary>
    SentElsewhere = 4,
}

/// <summary>What only the user can say about a message.</summary>
public enum MailQuestion
{
    /// <summary>Several contacts have this address, and it is not clear which one wrote.</summary>
    WhoIsIt = 1,

    /// <summary>Someone we don't know answered our message: "Add this person".</summary>
    AddPerson = 2,

    /// <summary>It may mean "don't write to me any more", or not.</summary>
    StopWriting = 3,
}

/// <summary>Whether an answer asks us to stop writing.</summary>
public enum Refusal
{
    None = 1,

    /// <summary>The whole answer is a no.</summary>
    Clear = 2,

    /// <summary>There is a no in it, and something else.</summary>
    Unclear = 3,
}

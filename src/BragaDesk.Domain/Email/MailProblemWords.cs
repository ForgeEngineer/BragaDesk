using BragaDesk.Domain.Enums;

namespace BragaDesk.Domain.Email;

/// <summary>A mail problem in words a person can act on. The server's own text is never shown or stored.</summary>
public static class MailProblemWords
{
    /// <param name="replyCode">The server's number (550), which a provider's support asks for.</param>
    public static string Of(MailProblem problem, int? replyCode = null)
    {
        var words = problem switch
        {
            MailProblem.WrongPassword => "The mail server didn't accept the username or password.",
            MailProblem.ServerNotFound => "There is no mail server with that name. Check how it is written.",
            MailProblem.CannotConnect => "The mail server didn't answer. Check the server name and the port, and your internet connection.",
            MailProblem.NotEncrypted => "This server doesn't offer an encrypted connection on that port, so it can't be used.",
            MailProblem.BadCertificate => "The server's security certificate isn't valid for that name. Check the server name; your provider can tell you the right one.",
            MailProblem.AddressNotAllowed => "That server name leads to a private network, so it can't be used.",
            MailProblem.SenderRefused => "The mail server doesn't let you send from this address. Check your email address and username in Settings.",
            MailProblem.RecipientRefused => "The mail server refused the recipient's address. It may be misspelled or no longer exist.",
            MailProblem.MessageRefused => "The mail server refused the message. Its text may have looked like spam, or your mailbox may be at its limit.",
            MailProblem.TryLater => "The mail server can't take it right now. Try again in a few minutes.",
            MailProblem.ConnectionLost => "The connection was lost before the message was handed over, so it was not sent.",
            MailProblem.UserSaidNotSent => "You said this one was not sent.",
            MailProblem.ReadingStopped => "The connection was lost while reading your messages. The next check goes on from there.",
            _ => throw new ArgumentOutOfRangeException(nameof(problem)),
        };
        return replyCode is { } code ? $"{words} (Code {code})" : words;
    }
}

using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Contacts;

namespace BragaDesk.Application.Features.Email;

/// <summary>Why an email is not sent. Nothing was saved or sent when one of these is returned. Codes are stable.</summary>
public static class EmailErrors
{
    public const string NotSetUpCode = "mail_not_set_up";
    public const string NotConnectedCode = "mailbox_not_connected";
    public const string NoIncomingCode = "no_incoming_mail";
    public const string PasswordNeededCode = "mailbox_password_needed";
    public const string NoAddressCode = "no_email_address";
    public const string RecipientChangedCode = "recipient_changed";
    public const string UnsafeAddressCode = "unsafe_address";
    public const string DailyLimitCode = "daily_email_limit";
    public const string EmailedRecentlyCode = "emailed_recently";
    public const string KeyUsedCode = "email_key_used";
    public const string NotUnknownCode = "email_not_unknown";

    public static Error NotSetUp { get; } = Error.Conflict(
        NotSetUpCode, "Email can't be connected on this computer yet: the folder for its keys is missing from the configuration (DataProtection__KeysPath, see docs/SETUP.md).");

    public static Error CantProtect { get; } = Error.Conflict(
        NotSetUpCode, "Email can't be connected here: this server can't protect the password of a mailbox, so none is saved. Everything else works. The log of the server says more.");

    public static Error Of(MailVaultState state) => state == MailVaultState.CantProtect ? CantProtect : NotSetUp;

    public static Error NotConnected { get; } = Error.Conflict(NotConnectedCode, "Your mailbox is not connected. You can connect it in Settings.");

    public static Error NoIncoming { get; } = Error.Conflict(
        NoIncomingCode, "There is no incoming server, so replies can't be read. Add it in Settings, under Incoming mail.");

    public static Error PasswordNeeded { get; } = Error.Conflict(PasswordNeededCode, "Your saved mailbox password can't be read any more. Type it again in Settings.");

    public static Error DoNotContact { get; } = Error.Conflict(ErrorCodes.DoNotContact, "This contact is marked Do Not Contact, so nothing was sent.");

    public static Error NotUnknown { get; } = Error.Conflict(NotUnknownCode, "This one was already settled. Nothing was sent.");

    public static Error KeyUsed { get; } = Error.Conflict(
        KeyUsedCode, "Another version of this message was already sent from here, so this one was not. Look at the timeline first.");

    public static Error EmailNotFound { get; } = Error.NotFound(message: "The email was not found.");

    public static Error NoAddress(string name) => Error.Rule(NoAddressCode, $"There is no email address for {name}. Add one, or choose someone else.");

    public static Error UnsafeAddress(string what) => Error.Rule(
        UnsafeAddressCode, $"{what} has a hidden line break or a character that can't be used in an email. Type it again, then try once more.");

    public static Error RecipientChanged(string address) => Error.Conflict(
        RecipientChangedCode, $"The email address changed to {address} since you opened this. Nothing was sent. Check it and send again.");

    public static Error DailyLimit(int limit) => Error.LimitReached(
        DailyLimitCode, $"You reached your limit of {limit} {(limit == 1 ? "email" : "emails")} for today. It starts again tomorrow, or change it in Settings.");

    /// <summary>
    /// 409 with <c>seen</c>, to send back with a yes; <c>when</c> if it is about the user's own email; and <c>team</c>, true when a
    /// teammate is part of it.
    /// </summary>
    public static Error ContactedRecently(AskedContact asked) => Error.Conflict(
        EmailedRecentlyCode, asked.Text, new Dictionary<string, object?> { ["when"] = asked.When, ["seen"] = asked.Seen, ["team"] = asked.IsAboutTeam });
}

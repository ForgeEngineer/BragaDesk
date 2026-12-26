using BragaDesk.Domain.Enums;

namespace BragaDesk.Domain.Common;

/// <summary>What counts as being in contact with someone.</summary>
public static class ContactRules
{
    /// <summary>We reached them or they reached us. Our own notes, and anything an import wrote, are not contact.</summary>
    /// <param name="isNoContact">An automatic answer, or an email that came back.</param>
    public static bool IsContact(ActivityDirection direction, bool isImported, bool isNoContact) =>
        !isImported && !isNoContact && direction is ActivityDirection.Inbound or ActivityDirection.Outbound;
}

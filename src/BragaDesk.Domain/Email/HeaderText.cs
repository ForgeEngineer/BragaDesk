using System.Text.RegularExpressions;

namespace BragaDesk.Domain.Email;

/// <summary>
/// What may go into the header of an email: names, addresses and the subject. A line break there would start a new header (an
/// extra recipient, for example), so it is refused, never silently removed.
/// </summary>
public static partial class HeaderText
{
    // Deliberately narrower than the standard: one plain address, nothing that could be read as a second one.
    [GeneratedRegex(@"\A[A-Za-z0-9.!#$%&'*+/=?^_`{|}~-]+@[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9-]*[A-Za-z0-9])?)+\z")]
    private static partial Regex Address();

    /// <summary>True for a line break in any form, and for any other control character.</summary>
    public static bool HasBreak(string? text) => text is not null && text.Any(c => char.IsControl(c) || c is '\u2028' or '\u2029');

    /// <summary>One address that can be put in a header as it is.</summary>
    public static bool IsAddress(string? text) => text is { Length: > 0 and <= Common.FieldLengths.Email } && Address().IsMatch(text);

    public static string DomainOf(string address) => address[(address.LastIndexOf('@') + 1)..].ToLowerInvariant();
}

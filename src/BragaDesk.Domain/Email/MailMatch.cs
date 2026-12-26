namespace BragaDesk.Domain.Email;

/// <summary>Who a message belongs to: a company, a person at it, or a person without a company.</summary>
public readonly record struct MailContact(Guid? CompanyId, Guid? PersonId);

/// <param name="IsStranger">They answered our message from an address we don't have.</param>
/// <param name="IsUnclear">Several contacts have the address, and nothing says which one it was.</param>
public sealed record MailOwner(MailContact? Contact, bool IsStranger = false, bool IsUnclear = false);

/// <summary>Decides whose message it is, from what is known. Null: nobody's, so nothing about it may be kept.</summary>
public static class MailMatch
{
    /// <param name="answered">Who we wrote to in the message this one answers; null when it answers none of ours.</param>
    /// <param name="isSameAddress">The answer came from the very address we wrote to.</param>
    /// <param name="withAddress">Every live contact with exactly the address it came from.</param>
    /// <param name="wroteTo">Whom we wrote to at that address before.</param>
    public static MailOwner? Decide(
        MailContact? answered, bool isSameAddress, IReadOnlyCollection<MailContact> withAddress, IReadOnlyCollection<MailContact> wroteTo)
    {
        if (answered is { } to)
        {
            if (isSameAddress)
            {
                return new(to);
            }

            var colleagues = withAddress.Where(c => c.CompanyId is not null && c.CompanyId == to.CompanyId).ToList();
            if (Only(colleagues) is { } colleague)
            {
                return new(colleague);
            }

            if (Only(withAddress) is { } known)
            {
                return new(known);
            }

            // Somebody else there, or the same person from another address: it belongs to the company, not to the one we wrote to.
            return to.CompanyId is { } company ? new(new MailContact(company, null), IsStranger: withAddress.Count == 0) : new(to);
        }

        if (withAddress.Count == 0)
        {
            return null;
        }

        return Only(withAddress) is { } one ? new(one)
            : Only(withAddress.Where(wroteTo.Contains).ToList()) is { } written ? new(written)
            : new(null, IsUnclear: true);
    }

    // A person and their own company sharing an address is one contact: the person.
    private static MailContact? Only(IReadOnlyCollection<MailContact> contacts)
    {
        var people = contacts.Where(c => c.PersonId is not null).Distinct().ToList();
        var left = contacts.Where(c => c.PersonId is not null || !people.Exists(p => p.CompanyId == c.CompanyId)).Distinct().ToList();
        return left.Count == 1 ? left[0] : null;
    }
}

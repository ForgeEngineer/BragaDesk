using BragaDesk.Domain.Common;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Domain.Entities;

/// <summary>
/// A contact. May belong to a company or stand alone (solo customers). When linked, the relationship
/// status is the company's; <see cref="Status"/> is used only while the person has no company.
/// </summary>
public sealed class Person : ObservedEntity, IAccountOwned
{
    /// <summary>One field: imported names look like "Rod (Rodrick) Pennywhistle".</summary>
    public const int NameMaxLength = FieldLengths.Name;

    private Person()
    {
        Name = string.Empty;
        Tags = [];
    }

    public Guid AccountId { get; private set; }

    public string Name { get; private set; }

    public string? Title { get; private set; }

    public string? Email { get; private set; }

    public string? Phone { get; private set; }

    public string? LinkedInUrl { get; private set; }

    public Guid? CompanyId { get; private set; }

    /// <summary>
    /// The one person to contact first at their company (at most one non-deleted per company; a unique index backs it).
    /// Cleared when the person leaves the company or is deleted.
    /// </summary>
    public bool IsPrimaryContact { get; private set; }

    /// <summary>Used only when <see cref="CompanyId"/> is null. Read <see cref="EffectiveStatus"/> instead.</summary>
    public RelationshipStatus Status { get; private set; }

    public Source Source { get; private set; }

    public bool DoNotContact { get; private set; }

    public IReadOnlyList<string> Tags { get; private set; }

    /// <summary>Email to the present address came back for good: "This address doesn't work". Another address clears it.</summary>
    public DateTime? EmailFailedUtc { get; private set; }

    /// <summary>An email to <paramref name="address"/> came back. Changes nothing when that is no longer the address.</summary>
    public bool MarkEmailFailed(string address, DateTime utcNow)
    {
        if (!string.Equals(Email, address, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        EmailFailedUtc = Guard.Utc(utcNow, nameof(utcNow));
        return true;
    }

    public static Person Create(
        Guid accountId,
        string name,
        Guid? companyId = null,
        RelationshipStatus status = RelationshipStatus.Lead,
        Source source = Source.Other) =>
        new()
        {
            AccountId = Guard.NotEmpty(accountId, nameof(AccountId)),
            Name = Guard.Text(name, nameof(Name), NameMaxLength),
            CompanyId = Guard.OptionalId(companyId, nameof(CompanyId)),
            Status = Guard.Defined(status, nameof(Status)),
            Source = Guard.Defined(source, nameof(Source)),
        };

    /// <summary>Replaces name and contact details. Blank optional values clear the field.</summary>
    public void UpdateDetails(
        string name,
        string? title,
        string? email,
        string? phone,
        string? linkedInUrl,
        Source source)
    {
        var values = (
            Name: Guard.Text(name, nameof(Name), NameMaxLength),
            Title: Guard.OptionalText(title, nameof(Title), FieldLengths.Title),
            Email: Guard.OptionalText(email, nameof(Email), FieldLengths.Email),
            Phone: Guard.OptionalText(phone, nameof(Phone), FieldLengths.Phone),
            LinkedInUrl: Guard.OptionalText(linkedInUrl, nameof(LinkedInUrl), FieldLengths.Url),
            Source: Guard.Defined(source, nameof(Source)));

        if (!string.Equals(values.Email, Email, StringComparison.OrdinalIgnoreCase))
        {
            EmailFailedUtc = null;
        }

        (Name, Title, Email, Phone, LinkedInUrl, Source) = values;
    }

    /// <summary>Moves to a company. The person does not stay a primary contact unless it is the company they are already in.</summary>
    public void MoveToCompany(Guid companyId)
    {
        Guard.NotEmpty(companyId, nameof(CompanyId));
        if (companyId != CompanyId)
        {
            IsPrimaryContact = false;
        }

        CompanyId = companyId;
    }

    public void RemoveFromCompany()
    {
        CompanyId = null;
        IsPrimaryContact = false;
    }

    /// <summary>Makes this person their company's primary contact. The caller clears the previous one first.</summary>
    public void MakePrimaryContact()
    {
        if (CompanyId is null || IsDeleted)
        {
            throw new DomainException("Only a person who belongs to a company can be its primary contact.");
        }

        IsPrimaryContact = true;
    }

    public void ClearPrimaryContact() => IsPrimaryContact = false;

    public override void MarkDeleted(DateTime utcNow)
    {
        base.MarkDeleted(utcNow);
        IsPrimaryContact = false;
    }

    /// <summary>Sets the person's own status (shown only while the person has no company).</summary>
    public void ChangeStatus(RelationshipStatus status) => Status = Guard.Defined(status, nameof(Status));

    public void SetDoNotContact(bool doNotContact) => DoNotContact = doNotContact;

    public void SetTags(IEnumerable<string?>? tags) => Tags = TagRules.Normalize(tags);

    /// <summary>
    /// The relationship status to show and use: the company's when linked, else the person's.
    /// Pass the person's own company (or null when the person has none).
    /// </summary>
    public RelationshipStatus EffectiveStatus(Company? company)
    {
        EnsureOwnCompany(company);
        return company?.Status ?? Status;
    }

    /// <summary>True when the person or their company is Do Not Contact.</summary>
    public bool IsEffectivelyDoNotContact(Company? company)
    {
        EnsureOwnCompany(company);
        return DoNotContact || company?.DoNotContact == true;
    }

    /// <summary>Who is in charge of this person: whoever is in charge of their company when they have one.</summary>
    public Guid? EffectiveInCharge(Company? company)
    {
        EnsureOwnCompany(company);
        return company is null ? InChargeUserId : company.InChargeUserId;
    }

    // Guards against answering from the wrong company (or from none when one is linked).
    private void EnsureOwnCompany(Company? company)
    {
        if (CompanyId is null)
        {
            if (company is not null)
            {
                throw new DomainException("This person has no company; pass null.");
            }

            return;
        }

        if (company is null || company.Id != CompanyId)
        {
            throw new DomainException("Pass the person's own company.");
        }
    }
}

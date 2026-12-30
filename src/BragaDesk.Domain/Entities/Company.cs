using BragaDesk.Domain.Common;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Places;

namespace BragaDesk.Domain.Entities;

/// <summary>A customer or prospect business. Its <see cref="Status"/> is also the status of its people.</summary>
public sealed class Company : ObservedEntity, IAccountOwned
{
    public const int NameMaxLength = FieldLengths.Name;
    public const int StateMaxLength = 50;

    private Company()
    {
        Name = string.Empty;
        Tags = [];
    }

    public Guid AccountId { get; private set; }

    public string Name { get; private set; }

    public string? Website { get; private set; }

    public string? Phone { get; private set; }

    public string? Email { get; private set; }

    public string? Industry { get; private set; }

    public string? City { get; private set; }

    public string? State { get; private set; }

    /// <summary>"28202" or "28202-1234". Text, so that it keeps its zeros.</summary>
    public string? ZipCode { get; private set; }

    public Source Source { get; private set; }

    public RelationshipStatus Status { get; private set; }

    /// <summary>When set, Today never suggests contacting this company or its people, and cadences stop.</summary>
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

    public static Company Create(
        Guid accountId,
        string name,
        RelationshipStatus status = RelationshipStatus.Lead,
        Source source = Source.Other) =>
        new()
        {
            AccountId = Guard.NotEmpty(accountId, nameof(AccountId)),
            Name = Guard.Text(name, nameof(Name), NameMaxLength),
            Status = Guard.Defined(status, nameof(Status)),
            Source = Guard.Defined(source, nameof(Source)),
        };

    public void Rename(string name) => Name = Guard.Text(name, nameof(Name), NameMaxLength);

    /// <summary>Replaces the contact details. Blank values clear the field.</summary>
    public void UpdateDetails(
        string? website,
        string? phone,
        string? email,
        string? industry,
        string? city,
        string? state,
        Source source)
    {
        var values = (
            Website: Guard.OptionalText(website, nameof(Website), FieldLengths.Url),
            Phone: Guard.OptionalText(phone, nameof(Phone), FieldLengths.Phone),
            Email: Guard.OptionalText(email, nameof(Email), FieldLengths.Email),
            Industry: Guard.OptionalText(industry, nameof(Industry), FieldLengths.ShortText),
            City: Guard.OptionalText(city, nameof(City), FieldLengths.ShortText),
            State: Guard.OptionalText(state, nameof(State), StateMaxLength),
            Source: Guard.Defined(source, nameof(Source)));

        if (!string.Equals(values.Email, Email, StringComparison.OrdinalIgnoreCase))
        {
            EmailFailedUtc = null;
        }

        (Website, Phone, Email, Industry, City, State, Source) = values;
    }

    /// <summary>Blank removes it.</summary>
    public void SetZipCode(string? zipCode) => ZipCode = Guard.OptionalText(ZipCodes.Clean(zipCode), nameof(ZipCode), ZipCodes.MaxLength);

    public void ChangeStatus(RelationshipStatus status) => Status = Guard.Defined(status, nameof(Status));

    public void SetDoNotContact(bool doNotContact) => DoNotContact = doNotContact;

    public void SetTags(IEnumerable<string?>? tags) => Tags = TagRules.Normalize(tags);
}

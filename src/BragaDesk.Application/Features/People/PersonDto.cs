using BragaDesk.Application.Features.Tasks;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Application.Features.People;

/// <summary>
/// A person. <see cref="Status"/> and <see cref="DoNotContact"/> are the person's own values;
/// <see cref="EffectiveStatus"/> and <see cref="EffectiveDoNotContact"/> are what the app acts on (the company's
/// status when linked; Do Not Contact when the person or their company is).
/// </summary>
public sealed record PersonDto(
    Guid Id,
    string Name,
    string? Title,
    string? Email,
    string? Phone,
    string? LinkedInUrl,
    Guid? CompanyId,
    string? CompanyName,
    bool IsPrimaryContact,
    RelationshipStatus Status,
    RelationshipStatus EffectiveStatus,
    Source Source,
    bool DoNotContact,
    bool EffectiveDoNotContact,
    IReadOnlyList<string> Tags,
    DateTime CreatedUtc,
    DateTime UpdatedUtc)
{
    /// <summary>"This address doesn't work": an email to the present address came back.</summary>
    public bool EmailFails { get; init; }

    /// <summary>To their company, in whole miles from where the account starts. Null: not known, or no company.</summary>
    public int? DistanceMiles { get; init; }

    /// <summary>The user in charge: of their company when they have one; null: nobody.</summary>
    public Guid? InChargeUserId { get; init; }

    /// <summary>The earliest open task linked to this person, or null when they have none.</summary>
    public NextStepDto? NextStep { get; init; }

    /// <summary>
    /// No next step although there should be one: they were in contact with us before, or have an open deal. False for
    /// someone nobody has contacted yet, as for companies.
    /// </summary>
    public bool NeedsNextStep { get; init; }
}

/// <summary>
/// List filters (<c>?status=2&amp;companyId=…&amp;source=3&amp;tag=vip&amp;doNotContact=true</c>).
/// <see cref="Status"/> and <see cref="DoNotContact"/> match the EFFECTIVE values.
/// </summary>
public sealed record PersonListFilter
{
    public RelationshipStatus? Status { get; init; }

    public Guid? CompanyId { get; init; }

    public Source? Source { get; init; }

    /// <summary>Exact tags (<c>?tag=a&amp;tag=b</c>): a person must have ALL of them.</summary>
    public string[]? Tag { get; init; }

    public bool? DoNotContact { get; init; }

    /// <summary><c>me</c>, <c>nobody</c> or a user's id; the effective value, like the status.</summary>
    public string? InCharge { get; init; }

    /// <summary>true: only people without a distance: no company, or it isn't known where it is.</summary>
    public bool? WithoutPlace { get; init; }
}

/// <summary>Fields a people list may be sorted by (case-insensitive). The default is <see cref="Name"/>.</summary>
public static class PersonSortFields
{
    public const string Name = "name";
    public const string CreatedUtc = "createdUtc";
    public const string UpdatedUtc = "updatedUtc";

    /// <summary>By their company, as in the list of companies.</summary>
    public const string Nearest = "nearest";

    public static readonly IReadOnlySet<string> All =
        new HashSet<string>([Name, CreatedUtc, UpdatedUtc, Nearest], StringComparer.OrdinalIgnoreCase);
}

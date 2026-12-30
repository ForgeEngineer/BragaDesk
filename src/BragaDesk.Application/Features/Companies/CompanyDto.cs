using BragaDesk.Application.Features.Tasks;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Application.Features.Companies;

/// <summary>A company as lists and edits return it. Enums are sent as integers.</summary>
public sealed record CompanyDto(
    Guid Id,
    string Name,
    string? Website,
    string? Phone,
    string? Email,
    string? Industry,
    string? City,
    string? State,
    RelationshipStatus Status,
    Source Source,
    bool DoNotContact,
    IReadOnlyList<string> Tags,
    DateTime CreatedUtc,
    DateTime UpdatedUtc)
{
    /// <summary>"28202" or "28202-1234".</summary>
    public string? ZipCode { get; init; }

    /// <summary>In whole miles from where the account starts. Null: no starting place, or it isn't known where the company is.</summary>
    public int? DistanceMiles { get; init; }

    /// <summary>"This address doesn't work": an email to the company's present address came back.</summary>
    public bool EmailFails { get; init; }

    /// <summary>The user in charge; null: nobody.</summary>
    public Guid? InChargeUserId { get; init; }

    public PrimaryContactDto? PrimaryContact { get; init; }

    /// <summary>The earliest open task linked to the company, its people or its deals; null when there is none.</summary>
    public NextStepDto? NextStep { get; init; }

    /// <summary>
    /// No next step although there should be one: the company was contacted before (or contacted us), or has an open deal.
    /// False for a company nobody has contacted yet, where "no next step" says nothing useful.
    /// </summary>
    public bool NeedsNextStep { get; init; }
}

/// <summary>The person to contact first at a company.</summary>
public sealed record PrimaryContactDto(
    Guid Id, string Name, string? Title, string? Email, string? Phone, string? LinkedInUrl, bool DoNotContact, bool EmailFails = false);

/// <summary>Live records linked to a company: non-deleted people, open deals and open tasks.</summary>
public sealed record CompanyCounts(int People, int OpenDeals, int OpenTasks);

/// <summary>GET /companies/{id}: the company plus its counts.</summary>
public sealed record CompanyDetailsDto(CompanyDto Company, CompanyCounts Counts);

/// <summary>List filters, bound from the query string (<c>?status=1&amp;source=2&amp;tag=roofing&amp;tag=east&amp;doNotContact=false&amp;view=neverContacted&amp;reachable=true</c>).</summary>
public sealed record CompanyListFilter
{
    public RelationshipStatus? Status { get; init; }

    public Source? Source { get; init; }

    /// <summary>
    /// Exact tags (<c>?tag=a&amp;tag=b</c>): a company must have ALL of them. Compared after the same normalization tags get
    /// when stored (trimmed, lower-case).
    /// </summary>
    public string[]? Tag { get; init; }

    public bool? DoNotContact { get; init; }

    /// <summary>A preset view, combined with the other filters.</summary>
    public CompanyView? View { get; init; }

    /// <summary>
    /// true: the company has a phone or email, or a person with an email, phone or LinkedIn URL; false: it has none of these.
    /// </summary>
    public bool? Reachable { get; init; }

    /// <summary><c>me</c>, <c>nobody</c> or a user's id.</summary>
    public string? InCharge { get; init; }

    /// <summary>Companies an import created from this moment on (its <c>importedUtc</c>), the moment included.</summary>
    public DateTime? ImportedFrom { get; init; }

    /// <summary>Companies an import created up to this moment, the moment included.</summary>
    public DateTime? ImportedTo { get; init; }

    /// <summary>true: only companies without a distance, because their city or ZIP code is missing or isn't found.</summary>
    public bool? WithoutPlace { get; init; }
}

/// <summary>
/// Preset company views (<c>?view=neverContacted</c>, case-insensitive). "Contact" is an Inbound or Outbound activity
/// linked to the company, its current people or its deals; Internal notes never count.
/// </summary>
public enum CompanyView
{
    /// <summary>No contact yet. Do Not Contact companies are left out.</summary>
    NeverContacted = 1,

    /// <summary>The latest contact is ours (Outbound). Do Not Contact companies are left out.</summary>
    WaitingOnReply = 2,

    /// <summary>At least one open deal.</summary>
    ActiveDeal = 3,

    /// <summary>Status is Customer.</summary>
    Customers = 4,
}

/// <summary>GET /companies/view-counts: how many companies each view holds under the same filters and search. <see cref="All"/> is no view at all.</summary>
public sealed record CompanyViewCounts(int All, int NeverContacted, int WaitingOnReply, int ActiveDeal, int Customers);

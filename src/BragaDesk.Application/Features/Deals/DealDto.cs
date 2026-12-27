using BragaDesk.Application.Features.Tasks;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Application.Features.Deals;

/// <summary>
/// A deal. <see cref="Value"/> is only ever what the user stated (USD). Company/person names are read for display;
/// the ids are what the client sends back.
/// </summary>
public sealed record DealDto(
    Guid Id,
    string Title,
    Guid? CompanyId,
    string? CompanyName,
    Guid? PersonId,
    string? PersonName,
    DealStage Stage,
    bool IsOpen,
    decimal? Value,
    DateOnly? ExpiresOn,
    DateOnly? ExpectedCloseOn,
    string? ProposalUrl,
    DateTime? WonUtc,
    DateTime? LostUtc,
    string? LostReason,
    DateTime CreatedUtc,
    DateTime UpdatedUtc)
{
    /// <summary>A deal follows its company, else its person: whoever is in charge of them. Null: nobody.</summary>
    public Guid? InChargeUserId { get; init; }

    /// <summary>The earliest open task linked to this deal, or null when it has none.</summary>
    public NextStepDto? NextStep { get; init; }
}

/// <summary>List filters (<c>?stage=3&amp;open=true&amp;companyId=…&amp;personId=…&amp;hasNextStep=false</c>).</summary>
public sealed record DealListFilter
{
    public DealStage? Stage { get; init; }

    /// <summary>true: open deals only; false: Won or Lost only; absent: all.</summary>
    public bool? Open { get; init; }

    public Guid? CompanyId { get; init; }

    public Guid? PersonId { get; init; }

    /// <summary><c>me</c>, <c>nobody</c> or a user's id.</summary>
    public string? InCharge { get; init; }

    /// <summary>true: deals with an open task linked to them; false: deals without one.</summary>
    public bool? HasNextStep { get; init; }
}

/// <summary>
/// Fields a deal list may be sorted by (case-insensitive). Without sortBy the list is most recently updated first;
/// expiresOn and value put deals without one last.
/// </summary>
public static class DealSortFields
{
    public const string UpdatedUtc = "updatedUtc";
    public const string ExpiresOn = "expiresOn";
    public const string Value = "value";

    public static readonly IReadOnlySet<string> All =
        new HashSet<string>([UpdatedUtc, ExpiresOn, Value], StringComparer.OrdinalIgnoreCase);
}

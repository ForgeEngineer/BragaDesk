using BragaDesk.Domain.Common;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Domain.Entities;

/// <summary>
/// An opportunity in the one default pipeline. Linked to a company, a person, or both.
/// <see cref="Value"/> is only ever what the user stated (USD); the AI never fills it in.
/// Won and Lost are closed: a closed deal does not move until it is reopened.
/// </summary>
public sealed class Deal : SoftDeletableEntity, IAccountOwned
{
    public const int TitleMaxLength = FieldLengths.Title;
    public const int LostReasonMaxLength = FieldLengths.Reason;

    /// <summary>Longer than other URLs: document-sharing links carry long ids and query strings.</summary>
    public const int ProposalUrlMaxLength = 1000;

    /// <summary>Fits the decimal(18,2) column.</summary>
    public const decimal MaxValue = 9_999_999_999_999_999.99m;

    private Deal()
    {
        Title = string.Empty;
    }

    public Guid AccountId { get; private set; }

    public string Title { get; private set; }

    public Guid? CompanyId { get; private set; }

    public Guid? PersonId { get; private set; }

    public DealStage Stage { get; private set; }

    /// <summary>USD, user-stated only, at most 2 decimals.</summary>
    public decimal? Value { get; private set; }

    /// <summary>When the quote/proposal expires.</summary>
    public DateOnly? ExpiresOn { get; private set; }

    public DateOnly? ExpectedCloseOn { get; private set; }

    /// <summary>Link to the proposal or quote document. Always an absolute http/https URL.</summary>
    public string? ProposalUrl { get; private set; }

    public DateTime? WonUtc { get; private set; }

    public DateTime? LostUtc { get; private set; }

    public string? LostReason { get; private set; }

    public bool IsOpen => Stage is not (DealStage.Won or DealStage.Lost);

    public static Deal Create(
        Guid accountId,
        string title,
        Guid? companyId,
        Guid? personId,
        DealStage stage = DealStage.New,
        decimal? value = null,
        DateOnly? expiresOn = null,
        DateOnly? expectedCloseOn = null,
        string? proposalUrl = null)
    {
        RequireLink(companyId, personId);

        return new Deal
        {
            AccountId = Guard.NotEmpty(accountId, nameof(AccountId)),
            Title = Guard.Text(title, nameof(Title), TitleMaxLength),
            CompanyId = Guard.OptionalId(companyId, nameof(CompanyId)),
            PersonId = Guard.OptionalId(personId, nameof(PersonId)),
            Stage = OpenStage(stage),
            Value = ValidValue(value),
            ExpiresOn = expiresOn,
            ExpectedCloseOn = expectedCloseOn,
            ProposalUrl = ValidProposalUrl(proposalUrl),
        };
    }

    public void Rename(string title) => Title = Guard.Text(title, nameof(Title), TitleMaxLength);

    /// <summary>Changes who the deal is with. As when it was created, it needs a company or a person.</summary>
    public void LinkTo(Guid? companyId, Guid? personId)
    {
        RequireLink(companyId, personId);
        var company = Guard.OptionalId(companyId, nameof(CompanyId));
        PersonId = Guard.OptionalId(personId, nameof(PersonId));
        CompanyId = company;
    }

    /// <summary>Moves an open deal to another open stage. Use <see cref="MarkWon"/> / <see cref="MarkLost"/> to close it.</summary>
    public void MoveToStage(DealStage stage)
    {
        EnsureOpen();
        Stage = OpenStage(stage);
    }

    public void MarkWon(DateTime utcNow)
    {
        EnsureOpen();
        WonUtc = Guard.Utc(utcNow, nameof(utcNow));
        Stage = DealStage.Won;
    }

    public void MarkLost(DateTime utcNow, string? reason = null)
    {
        EnsureOpen();
        var lostUtc = Guard.Utc(utcNow, nameof(utcNow));
        LostReason = Guard.OptionalText(reason, nameof(LostReason), LostReasonMaxLength);
        LostUtc = lostUtc;
        Stage = DealStage.Lost;
    }

    /// <summary>Reopens a Won or Lost deal at an open stage and clears the close details.</summary>
    public void Reopen(DealStage stage)
    {
        if (IsOpen)
        {
            throw new DomainException("Only a won or lost deal can be reopened.");
        }

        Stage = OpenStage(stage);
        WonUtc = null;
        LostUtc = null;
        LostReason = null;
    }

    /// <summary>Sets the user-stated value (USD); null clears it.</summary>
    public void SetValue(decimal? value) => Value = ValidValue(value);

    public void SetExpiresOn(DateOnly? expiresOn) => ExpiresOn = expiresOn;

    public void SetExpectedCloseOn(DateOnly? expectedCloseOn) => ExpectedCloseOn = expectedCloseOn;

    /// <summary>Sets the proposal link; blank clears it.</summary>
    public void SetProposalUrl(string? proposalUrl) => ProposalUrl = ValidProposalUrl(proposalUrl);

    private void EnsureOpen()
    {
        if (!IsOpen)
        {
            throw new DomainException($"The deal is {Stage}; reopen it first.");
        }
    }

    private static DealStage OpenStage(DealStage stage)
    {
        Guard.Defined(stage, nameof(Stage));
        return stage is DealStage.Won or DealStage.Lost
            ? throw new DomainException($"Use {nameof(MarkWon)} or {nameof(MarkLost)} to close a deal.")
            : stage;
    }

    private static string? ValidProposalUrl(string? value)
    {
        var url = Guard.OptionalText(value, nameof(ProposalUrl), ProposalUrlMaxLength);
        return url is null || WebLink.IsHttpUrl(url)
            ? url
            : throw new DomainException($"{nameof(ProposalUrl)} must be an absolute http or https URL.");
    }

    private static decimal? ValidValue(decimal? value)
    {
        if (value is not { } v)
        {
            return null;
        }

        if (v < 0)
        {
            throw new DomainException($"{nameof(Value)} must be zero or more.");
        }

        if (v > MaxValue)
        {
            throw new DomainException($"{nameof(Value)} is too large.");
        }

        if (decimal.Round(v, 2) != v)
        {
            throw new DomainException($"{nameof(Value)} must have at most 2 decimals.");
        }

        return v;
    }

    private static void RequireLink(Guid? companyId, Guid? personId)
    {
        if (companyId is null && personId is null)
        {
            throw new DomainException("A deal needs a company or a person.");
        }
    }
}

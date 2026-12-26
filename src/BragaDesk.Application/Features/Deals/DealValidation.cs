using BragaDesk.Application.Common.Validation;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using FluentValidation;

namespace BragaDesk.Application.Features.Deals;

internal static class DealValidation
{
    public static bool IsOpenStage(DealStage stage) =>
        Enum.IsDefined(stage) && stage is not (DealStage.Won or DealStage.Lost);

    /// <summary>The Deal value rules (≥ 0, ≤ max, at most 2 decimals). Never rounded: a wrong value is refused.</summary>
    public static IRuleBuilderOptions<T, decimal?> ValidDealValue<T>(this IRuleBuilder<T, decimal?> rule) =>
        rule
            .Must(v => v is null || v >= 0).WithMessage("{PropertyName} must be zero or more.")
            .Must(v => v is null || v <= Deal.MaxValue).WithMessage("{PropertyName} is too large.")
            .Must(v => v is null || decimal.Round(v.Value, 2) == v.Value).WithMessage("{PropertyName} must have at most 2 decimals.");

    /// <summary>Optional proposal link: blank clears it, otherwise an absolute http/https URL.</summary>
    public static IRuleBuilderOptions<T, string?> ValidProposalUrl<T>(this IRuleBuilder<T, string?> rule) =>
        rule.OptionalText(Deal.ProposalUrlMaxLength)
            .Must(v => string.IsNullOrWhiteSpace(v) || WebLink.IsHttpUrl(v))
            .WithMessage("{PropertyName} must be a full web address starting with http:// or https://.");

    public const string OpenStageMessage =
        "{PropertyName} must be an open stage (New, Contacted, Meeting, ProposalSent). Use the won/lost endpoints to close a deal.";
}

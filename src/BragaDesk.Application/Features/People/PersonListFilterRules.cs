using BragaDesk.Application.Common.Validation;
using FluentValidation;

namespace BragaDesk.Application.Features.People;

/// <summary>A query that takes the people list filters (the list and the tag counts).</summary>
public interface IPersonFilterQuery
{
    PersonListFilter? Filter { get; }
}

internal static class PersonListFilterRules
{
    public static void AddFilterRules<T>(this AbstractValidator<T> v)
        where T : IPersonFilterQuery
    {
        v.RuleFor(q => q.Filter!.Status).IsInEnum().When(q => q.Filter?.Status is not null).OverridePropertyName("status");
        v.RuleFor(q => q.Filter!.Source).IsInEnum().When(q => q.Filter?.Source is not null).OverridePropertyName("source");
        v.RuleFor(q => q.Filter!.InCharge).Must(InChargeChoice.IsValid).When(q => q.Filter is not null).WithMessage(InChargeChoice.Message).OverridePropertyName("inCharge");
        v.RuleFor(q => q.Filter!.Tag).ValidTags().When(q => q.Filter is not null).OverridePropertyName("tag");
    }
}

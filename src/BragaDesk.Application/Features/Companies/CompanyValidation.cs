using BragaDesk.Application.Common.Validation;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Places;
using FluentValidation;

namespace BragaDesk.Application.Features.Companies;

/// <summary>The editable fields of a company, shared by create and update.</summary>
public interface ICompanyFields
{
    string? Name { get; }
    string? Website { get; }
    string? Phone { get; }
    string? Email { get; }
    string? Industry { get; }
    string? City { get; }
    string? State { get; }
    string? ZipCode { get; }
    Source Source { get; }
}

internal static class CompanyValidation
{
    public static void AddFieldRules<T>(AbstractValidator<T> v)
        where T : ICompanyFields
    {
        v.RuleFor(c => c.Name).RequiredText(Company.NameMaxLength);
        v.RuleFor(c => c.Website).OptionalText(FieldLengths.Url);
        v.RuleFor(c => c.Phone).OptionalText(FieldLengths.Phone);
        v.RuleFor(c => c.Email).OptionalEmail();
        v.RuleFor(c => c.Industry).OptionalText(FieldLengths.ShortText);
        v.RuleFor(c => c.City).OptionalText(FieldLengths.ShortText);
        v.RuleFor(c => c.State).OptionalText(Company.StateMaxLength);
        v.RuleFor(c => c.ZipCode).OptionalText(ZipCodes.MaxLength);
        v.RuleFor(c => c.Source).IsInEnum();
    }
}

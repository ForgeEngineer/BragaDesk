using BragaDesk.Application.Common.Validation;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using FluentValidation;

namespace BragaDesk.Application.Features.People;

/// <summary>The editable fields of a person, shared by create and update.</summary>
public interface IPersonFields
{
    string? Name { get; }
    string? Title { get; }
    string? Email { get; }
    string? Phone { get; }
    string? LinkedInUrl { get; }
    Source Source { get; }
}

internal static class PersonValidation
{
    public static void AddFieldRules<T>(AbstractValidator<T> v)
        where T : IPersonFields
    {
        v.RuleFor(p => p.Name).RequiredText(Person.NameMaxLength);
        v.RuleFor(p => p.Title).OptionalText(FieldLengths.Title);
        v.RuleFor(p => p.Email).OptionalEmail();
        v.RuleFor(p => p.Phone).OptionalText(FieldLengths.Phone);
        v.RuleFor(p => p.LinkedInUrl).OptionalText(FieldLengths.Url);
        v.RuleFor(p => p.Source).IsInEnum();
    }
}

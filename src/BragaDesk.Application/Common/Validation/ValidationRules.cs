using BragaDesk.Domain.Common;
using FluentValidation;

namespace BragaDesk.Application.Common.Validation;

/// <summary>Rules shared by several validators. Limits come from the Domain constants, never literals.</summary>
public static class ValidationRules
{
    /// <summary>Required text: not blank, at most <paramref name="maxLength"/> characters once trimmed.</summary>
    public static IRuleBuilderOptions<T, string?> RequiredText<T>(this IRuleBuilder<T, string?> rule, int maxLength) =>
        rule
            .Must(v => !string.IsNullOrWhiteSpace(v)).WithMessage("{PropertyName} is required.")
            .Must(v => v is null || v.Trim().Length <= maxLength)
            .WithMessage($"{{PropertyName}} must be at most {maxLength} characters.");

    /// <summary>Optional text: blank is fine (it clears the field), otherwise at most <paramref name="maxLength"/> once trimmed.</summary>
    public static IRuleBuilderOptions<T, string?> OptionalText<T>(this IRuleBuilder<T, string?> rule, int maxLength) =>
        rule.Must(v => string.IsNullOrWhiteSpace(v) || v.Trim().Length <= maxLength)
            .WithMessage($"{{PropertyName}} must be at most {maxLength} characters.");

    /// <summary>Optional email: blank is fine, otherwise a plausible address within the length limit.</summary>
    public static IRuleBuilderOptions<T, string?> OptionalEmail<T>(this IRuleBuilder<T, string?> rule) =>
        rule.OptionalText(FieldLengths.Email)
            .Must(v => string.IsNullOrWhiteSpace(v) || IsPlausibleEmail(v.Trim()))
            .WithMessage("{PropertyName} is not a valid email address.");

    /// <summary>Tags as <see cref="TagRules"/> will store them: each at most 50 characters, at most 20 distinct.</summary>
    public static IRuleBuilderOptions<T, IReadOnlyList<string?>?> ValidTags<T>(this IRuleBuilder<T, IReadOnlyList<string?>?> rule) =>
        rule
            .Must(tags => tags is null || tags.All(t => t is null || t.Trim().Length <= TagRules.MaxLength))
            .WithMessage($"A tag must be at most {TagRules.MaxLength} characters.")
            .Must(tags => tags is null || DistinctCount(tags) <= TagRules.MaxCount)
            .WithMessage($"At most {TagRules.MaxCount} tags are allowed.");

    /// <summary>Optional id: null is fine, the empty Guid is not.</summary>
    public static IRuleBuilderOptions<T, Guid?> OptionalId<T>(this IRuleBuilder<T, Guid?> rule) =>
        rule.Must(id => id != Guid.Empty).WithMessage("{PropertyName} must not be an empty id.");

    private static int DistinctCount(IEnumerable<string?> tags) =>
        tags.Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t!.Trim().ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .Count();

    // One "@" with text on both sides and a dot in the domain. Deliberately loose: the address is only used for mailto:.
    internal static bool IsPlausibleEmail(string value)
    {
        var at = value.IndexOf('@');
        return at > 0
               && at == value.LastIndexOf('@')
               && at < value.Length - 1
               && value[(at + 1)..].Contains('.')
               && !value.Any(char.IsWhiteSpace);
    }
}

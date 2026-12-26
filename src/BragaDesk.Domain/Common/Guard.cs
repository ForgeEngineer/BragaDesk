namespace BragaDesk.Domain.Common;

internal static class Guard
{
    public static Guid NotEmpty(Guid value, string name) =>
        value == Guid.Empty ? throw new DomainException($"{name} is required.") : value;

    /// <summary>An optional id: null is allowed, <see cref="Guid.Empty"/> is not (it signals a bug upstream).</summary>
    public static Guid? OptionalId(Guid? value, string name) =>
        value == Guid.Empty ? throw new DomainException($"{name} must not be an empty id.") : value;

    /// <summary>Requires non-blank text, trims it and enforces a maximum length.</summary>
    public static string Text(string? value, string name, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainException($"{name} is required.");
        }

        return MaxLength(value.Trim(), name, maxLength);
    }

    /// <summary>Optional text: blank becomes null; otherwise trimmed and length-checked.</summary>
    public static string? OptionalText(string? value, string name, int maxLength) =>
        string.IsNullOrWhiteSpace(value) ? null : MaxLength(value.Trim(), name, maxLength);

    public static int Range(int value, string name, int min, int max) =>
        value < min || value > max
            ? throw new DomainException($"{name} must be between {min} and {max}.")
            : value;

    public static decimal Money(decimal value, string name, decimal min, decimal max) =>
        value < min || value > max || decimal.Round(value, 2) != value
            ? throw new DomainException($"{name} must be between {min} and {max}, in whole cents.")
            : value;

    public static TEnum Defined<TEnum>(TEnum value, string name)
        where TEnum : struct, Enum =>
        Enum.IsDefined(value) ? value : throw new DomainException($"{name} has an unknown value '{value}'.");

    public static DateTime Utc(DateTime value, string name) =>
        value.Kind == DateTimeKind.Utc ? value : throw new DomainException($"{name} must be UTC.");

    private static string MaxLength(string trimmed, string name, int maxLength) =>
        trimmed.Length > maxLength
            ? throw new DomainException($"{name} must be at most {maxLength} characters.")
            : trimmed;
}

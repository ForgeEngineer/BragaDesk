namespace BragaDesk.Application.Common.Results;

/// <summary>
/// A business error. <see cref="Code"/> is stable and machine-readable (clients may switch on it);
/// <see cref="Message"/> is safe to show to the user. <see cref="FieldErrors"/> is set for validation errors.
/// <see cref="Details"/> carries extra machine-readable data (e.g. dependent counts); the API adds each entry to the
/// ProblemDetails as a top-level member.
/// </summary>
public sealed record Error(
    ErrorType Type,
    string Code,
    string Message,
    IReadOnlyDictionary<string, string[]>? FieldErrors = null,
    IReadOnlyDictionary<string, object?>? Details = null)
{
    public static Error NotFound(string code = ErrorCodes.NotFound, string message = "The requested item was not found.") =>
        new(ErrorType.NotFound, code, message);

    public static Error Validation(IReadOnlyDictionary<string, string[]> fieldErrors, string message = "One or more fields are invalid.") =>
        new(ErrorType.Validation, ErrorCodes.Validation, message, fieldErrors);

    /// <summary>A 422 for a business rule that input validation cannot see (it needs the stored data).</summary>
    public static Error Rule(string code, string message) => new(ErrorType.Validation, code, message);

    public static Error Conflict(string code, string message, IReadOnlyDictionary<string, object?>? details = null) =>
        new(ErrorType.Conflict, code, message, Details: details);

    public static Error Forbidden(string code, string message) => new(ErrorType.Forbidden, code, message);

    public static Error LimitReached(string code, string message) => new(ErrorType.LimitReached, code, message);

    public static Error Unavailable(string code, string message) => new(ErrorType.Unavailable, code, message);

    public static Error Unauthorized(string code, string message) => new(ErrorType.Unauthorized, code, message);
}

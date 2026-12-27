namespace BragaDesk.Application.Common.Results;

/// <summary>Not-found errors for ids the client sent. Another account's id looks exactly like a missing one.</summary>
public static class CrmErrors
{
    public static Error CompanyNotFound { get; } = Error.NotFound(message: "The company was not found.");

    public static Error PersonNotFound { get; } = Error.NotFound(message: "The person was not found.");

    public static Error DealNotFound { get; } = Error.NotFound(message: "The deal was not found.");

    public static Error ActivityNotFound { get; } = Error.NotFound(message: "The activity was not found.");

    public static Error TaskNotFound { get; } = Error.NotFound(message: "The task was not found.");

    public static Error TemplateNotFound { get; } = Error.NotFound(message: "The template was not found.");

    public static Error UserNotFound { get; } = Error.NotFound(message: "This user was not found on your team.");

    /// <summary>A member deletes only what they wrote themselves.</summary>
    public static Error NotYours { get; } = Error.Forbidden(ErrorCodes.NotYours, "Only a manager can delete what somebody else wrote.");

    /// <summary>No account in the token: nothing can be read or written (tenancy fails closed).</summary>
    public static Error NoAccount { get; } = Error.NotFound();
}

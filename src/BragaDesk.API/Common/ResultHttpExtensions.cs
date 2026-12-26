using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Import;
using Microsoft.AspNetCore.Mvc;

namespace BragaDesk.API.Common;

/// <summary>
/// The one place a <see cref="Result"/> becomes an HTTP response. Failures are ProblemDetails carrying a stable
/// <c>code</c> (and <c>errors</c> for validation): NotFound → 404, Validation → 422, Conflict → 409,
/// Forbidden → 403, LimitReached → 409, Unauthorized → 401, Unavailable → 503. An error's <c>Details</c> become top-level members
/// (e.g. <c>dependents</c> on <c>has_dependents</c>).
/// </summary>
public static class ResultHttpExtensions
{
    public static IActionResult ToActionResult<T>(this Result<T> result, ControllerBase controller) =>
        result.IsSuccess ? controller.Ok(result.Value) : Problem(result.Error!, controller);

    /// <summary>201 Created with a Location header on success (create endpoints).</summary>
    public static IActionResult ToCreatedResult<T>(this Result<T> result, ControllerBase controller, Func<T, string> location) =>
        result.IsSuccess ? controller.Created(location(result.Value), result.Value) : Problem(result.Error!, controller);

    /// <summary>200 with the file on success.</summary>
    public static IActionResult ToFileResult(this Result<CsvFile> result, ControllerBase controller) =>
        result.IsSuccess ? controller.File(result.Value.Content, "text/csv; charset=utf-8", result.Value.Name) : Problem(result.Error!, controller);

    public static IActionResult ToActionResult(this Result result, ControllerBase controller) =>
        result.IsSuccess ? controller.NoContent() : Problem(result.Error!, controller);

    public static int StatusCodeFor(ErrorType type) => type switch
    {
        ErrorType.NotFound => StatusCodes.Status404NotFound,
        ErrorType.Validation => StatusCodes.Status422UnprocessableEntity,
        ErrorType.Conflict => StatusCodes.Status409Conflict,
        ErrorType.Forbidden => StatusCodes.Status403Forbidden,
        ErrorType.LimitReached => StatusCodes.Status409Conflict,
        ErrorType.Unauthorized => StatusCodes.Status401Unauthorized,
        ErrorType.Unavailable => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status500InternalServerError,
    };

    private static ObjectResult Problem(Error error, ControllerBase controller)
    {
        var status = StatusCodeFor(error.Type);
        var problem = controller.ProblemDetailsFactory.CreateProblemDetails(
            controller.HttpContext,
            statusCode: status,
            detail: error.Message);

        problem.Extensions["code"] = error.Code;
        if (error.FieldErrors is { Count: > 0 } fieldErrors)
        {
            problem.Extensions["errors"] = fieldErrors;
        }

        foreach (var (key, value) in error.Details ?? new Dictionary<string, object?>())
        {
            problem.Extensions.TryAdd(key, value);
        }

        return new ObjectResult(problem)
        {
            StatusCode = status,
            ContentTypes = { "application/problem+json" },
        };
    }
}

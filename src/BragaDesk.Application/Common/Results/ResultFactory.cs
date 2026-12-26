using System.Collections.Concurrent;
using System.Reflection;

namespace BragaDesk.Application.Common.Results;

/// <summary>
/// Builds a failed <c>Result</c> / <c>Result&lt;T&gt;</c> when only the type is known (pipeline behaviors).
/// Every MediatR request in this app returns one of the two; anything else is a bug and throws.
/// </summary>
internal static class ResultFactory
{
    private static readonly ConcurrentDictionary<Type, Func<Error, object>> Factories = new();

    public static TResult Failure<TResult>(Error error) =>
        (TResult)Factories.GetOrAdd(typeof(TResult), Create)(error);

    private static Func<Error, object> Create(Type resultType)
    {
        if (resultType == typeof(Result))
        {
            return Result.Failure;
        }

        if (resultType.IsGenericType && resultType.GetGenericTypeDefinition() == typeof(Result<>))
        {
            var method = resultType.GetMethod(
                nameof(Result.Failure),
                BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly,
                [typeof(Error)])!;
            return error => method.Invoke(null, [error])!;
        }

        throw new InvalidOperationException(
            $"Requests must return Result or Result<T>; {resultType.Name} cannot carry a business error.");
    }
}

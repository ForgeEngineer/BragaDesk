using System.Collections.Concurrent;
using System.Reflection;
using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Demo;
using MediatR;

namespace BragaDesk.Application.Behaviors;

/// <summary>
/// First of all: what exists only in the demo (<see cref="OnlyInDemoAttribute"/>) or never happens there
/// (<see cref="NotInDemoAttribute"/>). In the demo it also turns <see cref="DemoLimitException"/>, thrown while saving, into an
/// answer the user can read.
/// </summary>
public sealed class DemoGuardBehavior<TRequest, TResponse>(DemoMode mode) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private static readonly ConcurrentDictionary<Type, (bool Only, string? Never)> Rules = new();

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        var (only, never) = Rules.GetOrAdd(
            request.GetType(), type => (type.GetCustomAttribute<OnlyInDemoAttribute>() is not null, type.GetCustomAttribute<NotInDemoAttribute>()?.Why));
        if (!mode.IsOn)
        {
            return only ? ResultFactory.Failure<TResponse>(Error.NotFound()) : await next();
        }

        if (never is not null)
        {
            return ResultFactory.Failure<TResponse>(Error.Conflict(DemoErrors.NotInDemoCode, never));
        }

        try
        {
            return await next();
        }
        catch (DemoLimitException e)
        {
            return ResultFactory.Failure<TResponse>(Error.LimitReached(DemoErrors.LimitCode, e.Message));
        }
    }
}

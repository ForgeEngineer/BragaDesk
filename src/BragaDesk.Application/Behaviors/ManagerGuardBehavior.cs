using System.Collections.Concurrent;
using System.Reflection;
using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using MediatR;

namespace BragaDesk.Application.Behaviors;

/// <summary>
/// Refuses (403 <c>owner_only</c>) a request marked <see cref="ManagerOnlyAttribute"/> from anybody who is not a manager. The
/// role is read from the database, not from the token, so a change counts at once.
/// </summary>
public sealed class ManagerGuardBehavior<TRequest, TResponse>(ITenantContext tenant, IUserAccess access) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private static readonly ConcurrentDictionary<Type, string?> Rules = new();

    public async Task<TResponse> Handle(TRequest request, RequestHandlerDelegate<TResponse> next, CancellationToken cancellationToken)
    {
        var what = Rules.GetOrAdd(request.GetType(), type => type.GetCustomAttribute<ManagerOnlyAttribute>()?.What);
        return what is null || await access.IsManagerAsync(tenant, cancellationToken)
            ? await next()
            : ResultFactory.Failure<TResponse>(Error.Forbidden(ErrorCodes.OwnerOnly, $"Only a manager can {what}."));
    }
}

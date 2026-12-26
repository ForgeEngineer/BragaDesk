using System.Collections.Concurrent;
using System.Reflection;
using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using MediatR;

namespace BragaDesk.Application.Behaviors;

/// <summary>
/// Returns NotFound for a request marked <see cref="RequiresModuleAttribute"/> when the caller's account
/// lacks that module (or does not exist).
/// A caller with no account in the token passes through: every account-owned query then returns zero rows
/// (tenancy fails closed in the data layer), so nothing leaks.
/// </summary>
public sealed class ModuleGuardBehavior<TRequest, TResponse>(
    ITenantContext tenant,
    IAccountRepository accounts) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    private static readonly ConcurrentDictionary<Type, AccountModules?> RequiredModules = new();

    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        var required = RequiredModules.GetOrAdd(
            request.GetType(),
            type => type.GetCustomAttribute<RequiresModuleAttribute>()?.Module);

        if (required is null || tenant.AccountId is not { } accountId)
        {
            return await next();
        }

        var modules = await accounts.GetModulesAsync(accountId, cancellationToken);
        if (modules is null || !modules.Value.HasFlag(required.Value))
        {
            return ResultFactory.Failure<TResponse>(Error.NotFound());
        }

        return await next();
    }
}

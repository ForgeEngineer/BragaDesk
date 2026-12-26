using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using MediatR;

namespace BragaDesk.Application.Behaviors;

/// <summary>
/// Blocks <see cref="IMutatingCommand"/> requests while the account is read-only, unless the command is
/// also <see cref="IAllowedWhenReadOnly"/>. Queries always pass.
/// </summary>
public sealed class ReadOnlyGuardBehavior<TRequest, TResponse>(IReadOnlyModeChecker readOnly)
    : IPipelineBehavior<TRequest, TResponse>
    where TRequest : notnull
{
    public async Task<TResponse> Handle(
        TRequest request,
        RequestHandlerDelegate<TResponse> next,
        CancellationToken cancellationToken)
    {
        if (request is IMutatingCommand
            and not IAllowedWhenReadOnly
            && await readOnly.IsReadOnlyAsync(cancellationToken))
        {
            return ResultFactory.Failure<TResponse>(Error.Forbidden(
                ErrorCodes.AccountReadOnly,
                "This account is read-only right now, so changes can't be saved."));
        }

        return await next();
    }
}

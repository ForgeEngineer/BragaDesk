using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Auth.Queries.GetMe;
using BragaDesk.Application.Interfaces;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Auth.Commands.FinishWelcome;

/// <summary>
/// The caller finished or skipped the introduction, or finished or hid "Getting started". Returns the same body as GET /auth/me.
/// </summary>
public sealed record FinishWelcomeCommand(WelcomePart Part) : IRequest<Result<MeDto>>, IAllowedWhenReadOnly;

public sealed class FinishWelcomeCommandValidator : AbstractValidator<FinishWelcomeCommand>
{
    public FinishWelcomeCommandValidator() => RuleFor(c => c.Part).IsInEnum();
}

public sealed class FinishWelcomeCommandHandler(ITenantContext tenant, IIdentityService identity, IMediator mediator)
    : IRequestHandler<FinishWelcomeCommand, Result<MeDto>>
{
    public async Task<Result<MeDto>> Handle(FinishWelcomeCommand request, CancellationToken cancellationToken)
    {
        if (tenant.UserId is not { } userId || !await identity.FinishWelcomeAsync(userId, request.Part, cancellationToken))
        {
            return Error.NotFound();
        }

        return await mediator.Send(new GetMeQuery(), cancellationToken);
    }
}

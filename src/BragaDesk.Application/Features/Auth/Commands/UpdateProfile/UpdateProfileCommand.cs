using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Features.Auth.Queries.GetMe;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Auth.Commands.UpdateProfile;

/// <summary>Changes the caller's own display name. Returns the same body as GET /auth/me.</summary>
public sealed record UpdateProfileCommand(string? Name) : IRequest<Result<MeDto>>, IAllowedWhenReadOnly;

public sealed class UpdateProfileCommandValidator : AbstractValidator<UpdateProfileCommand>
{
    public UpdateProfileCommandValidator() => RuleFor(c => c.Name).RequiredText(FieldLengths.Name);
}

public sealed class UpdateProfileCommandHandler(ITenantContext tenant, IIdentityService identity, IMediator mediator)
    : IRequestHandler<UpdateProfileCommand, Result<MeDto>>
{
    public async Task<Result<MeDto>> Handle(UpdateProfileCommand request, CancellationToken cancellationToken)
    {
        if (tenant.UserId is not { } userId || !await identity.RenameAsync(userId, request.Name!.Trim(), cancellationToken))
        {
            return Error.NotFound();
        }

        return await mediator.Send(new GetMeQuery(), cancellationToken);
    }
}

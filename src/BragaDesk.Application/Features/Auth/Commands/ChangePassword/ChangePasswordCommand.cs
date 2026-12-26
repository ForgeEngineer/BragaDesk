using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Auth.Commands.ChangePassword;

/// <summary>
/// Changes the caller's own password. The current one is required (a wrong one counts toward lockout and is a 422 on
/// <c>currentPassword</c>). Every session of the user is ended and a new one starts for the caller, so only the others are
/// signed out.
/// </summary>
public sealed record ChangePasswordCommand(string? CurrentPassword, string? NewPassword)
    : IRequest<Result<AuthSession>>, IAllowedWhenReadOnly;

public sealed class ChangePasswordCommandValidator : AbstractValidator<ChangePasswordCommand>
{
    public ChangePasswordCommandValidator()
    {
        // The full policy (length, character classes) is enforced by Identity; this only bounds the input.
        RuleFor(c => c.CurrentPassword).NotEmpty().MaximumLength(AuthLimits.PasswordMaxLength);
        RuleFor(c => c.NewPassword).NotEmpty().MaximumLength(AuthLimits.PasswordMaxLength);
        RuleFor(c => c.NewPassword)
            .Must((c, password) => password != c.CurrentPassword)
            .When(c => !string.IsNullOrEmpty(c.NewPassword))
            .WithMessage("The new password must be different from the current one.");
    }
}

public sealed class ChangePasswordCommandHandler(ITenantContext tenant, IIdentityService identity, AuthSessionFactory sessions)
    : IRequestHandler<ChangePasswordCommand, Result<AuthSession>>
{
    public async Task<Result<AuthSession>> Handle(ChangePasswordCommand request, CancellationToken cancellationToken)
    {
        if (tenant.UserId is not { } userId)
        {
            return Error.NotFound();
        }

        var user = await identity.ChangePasswordAsync(userId, request.CurrentPassword!, request.NewPassword!, cancellationToken);
        return user.IsFailure ? user.Error! : await sessions.StartAsync(user.Value, cancellationToken);
    }
}

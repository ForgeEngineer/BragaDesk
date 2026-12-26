using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Auth.Commands.Login;

public sealed record LoginCommand(string Email, string Password) : IRequest<Result<AuthSession>>, IAllowedWhenReadOnly;

public sealed class LoginCommandValidator : AbstractValidator<LoginCommand>
{
    public LoginCommandValidator()
    {
        // Shape only. No email-format rule: a 422 for "not an email" vs 401 for "unknown email" would be harmless,
        // but keeping login to "present and bounded" means every real attempt gets the same answer.
        RuleFor(c => c.Email).NotEmpty().MaximumLength(FieldLengths.Email);
        RuleFor(c => c.Password).NotEmpty().MaximumLength(AuthLimits.PasswordMaxLength);
    }
}

public sealed class LoginCommandHandler(IIdentityService identity, AuthSessionFactory sessions)
    : IRequestHandler<LoginCommand, Result<AuthSession>>
{
    public async Task<Result<AuthSession>> Handle(LoginCommand request, CancellationToken cancellationToken)
    {
        var user = await identity.CheckCredentialsAsync(request.Email.Trim(), request.Password, cancellationToken);
        if (user.IsFailure)
        {
            return user.Error!;
        }

        return await sessions.StartAsync(user.Value, cancellationToken);
    }
}

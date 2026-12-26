using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Auth.Commands.Register;

/// <summary>Creates a new Account with the caller as its Owner, then signs them in.</summary>
public sealed record RegisterCommand(string Email, string Password, string Name, string AccountName)
    : IRequest<Result<AuthSession>>, IAllowedWhenReadOnly;

public sealed class RegisterCommandValidator : AbstractValidator<RegisterCommand>
{
    public RegisterCommandValidator()
    {
        RuleFor(c => c.Email).NotEmpty().MaximumLength(FieldLengths.Email).EmailAddress();
        // The full policy (length, character classes) is enforced by Identity; this only bounds the input.
        RuleFor(c => c.Password).NotEmpty().MaximumLength(AuthLimits.PasswordMaxLength);
        RuleFor(c => c.Name).NotEmpty().MaximumLength(FieldLengths.Name);
        RuleFor(c => c.AccountName).NotEmpty().MaximumLength(Account.NameMaxLength);
    }
}

public sealed class RegisterCommandHandler(
    IRegistrationPolicy registration,
    IIdentityService identity,
    AuthSessionFactory sessions) : IRequestHandler<RegisterCommand, Result<AuthSession>>
{
    public async Task<Result<AuthSession>> Handle(RegisterCommand request, CancellationToken cancellationToken)
    {
        // Closed registration looks like no endpoint at all.
        if (!registration.IsRegistrationAllowed)
        {
            return Error.NotFound();
        }

        var user = await identity.RegisterAsync(
            request.Email.Trim(), request.Password, request.Name.Trim(), request.AccountName.Trim(), cancellationToken);
        if (user.IsFailure)
        {
            return user.Error!;
        }

        return await sessions.StartAsync(user.Value, cancellationToken);
    }
}

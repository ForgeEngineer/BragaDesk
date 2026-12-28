using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Auth;
using BragaDesk.Application.Features.Auth.Commands.Register;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Demo;

/// <summary>"Look around": an account of its own for this visitor, full of invented data, for one day. They are signed in at once.</summary>
/// <param name="TimeZoneId">Of their browser, so that "this morning" is their morning. Unknown ones are ignored.</param>
[OnlyInDemo]
public sealed record LookAroundCommand(string? TimeZoneId) : IRequest<Result<AuthSession>>, IAllowedWhenReadOnly;

public sealed class LookAroundCommandHandler(IDemoAccounts demo, AuthSessionFactory sessions) : IRequestHandler<LookAroundCommand, Result<AuthSession>>
{
    public async Task<Result<AuthSession>> Handle(LookAroundCommand request, CancellationToken cancellationToken)
    {
        var user = await demo.LookAroundAsync(DemoZone.Of(request.TimeZoneId), cancellationToken);
        return user.IsFailure ? user.Error! : await sessions.StartAsync(user.Value, cancellationToken);
    }
}

/// <summary>"Create an account": like the normal one, for some days, with the invented customers or empty.</summary>
[OnlyInDemo]
public sealed record CreateDemoAccountCommand(string Email, string Password, string Name, string AccountName, bool WithSampleData, string? TimeZoneId)
    : IRequest<Result<AuthSession>>, IAllowedWhenReadOnly
{
    /// <summary>Holds a password, so it never says what is in it.</summary>
    public override string ToString() => nameof(CreateDemoAccountCommand);
}

public sealed class CreateDemoAccountCommandValidator : AbstractValidator<CreateDemoAccountCommand>
{
    public CreateDemoAccountCommandValidator()
    {
        // The rules of the normal form.
        RuleFor(c => c.Email).NotEmpty().MaximumLength(FieldLengths.Email).EmailAddress();
        RuleFor(c => c.Password).NotEmpty().MaximumLength(AuthLimits.PasswordMaxLength);
        RuleFor(c => c.Name).NotEmpty().MaximumLength(FieldLengths.Name);
        RuleFor(c => c.AccountName).NotEmpty().MaximumLength(Account.NameMaxLength);
    }
}

public sealed class CreateDemoAccountCommandHandler(IDemoAccounts demo, AuthSessionFactory sessions) : IRequestHandler<CreateDemoAccountCommand, Result<AuthSession>>
{
    public async Task<Result<AuthSession>> Handle(CreateDemoAccountCommand request, CancellationToken cancellationToken)
    {
        var user = await demo.CreateAsync(
            new RegisterCommand(request.Email.Trim(), request.Password, request.Name.Trim(), request.AccountName.Trim()),
            request.WithSampleData, DemoZone.Of(request.TimeZoneId), cancellationToken);
        return user.IsFailure ? user.Error! : await sessions.StartAsync(user.Value, cancellationToken);
    }
}

internal static class DemoZone
{
    public static string Of(string? timeZoneId) => Account.IsKnownTimeZoneId(timeZoneId) ? timeZoneId!.Trim() : AccountDefaults.TimeZoneId;
}

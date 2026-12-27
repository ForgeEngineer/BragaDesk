using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Auth;

/// <summary>What the invited person sees before they join.</summary>
/// <param name="EmailTaken">There is a user with this email already, so they can't join with it. Said only to whoever has a valid link.</param>
public sealed record OpenInviteDto(string AccountName, string InvitedBy, string Email, string Role, bool EmailTaken);

public sealed record OpenResetDto(string Name, string Email);

// The token is never checked for its form here: a wrong one gets the same answer as an old one.

public sealed record OpenInviteQuery(string? Token) : IRequest<Result<OpenInviteDto>>;

/// <summary>Joins the account of the invite with its email and role, then signs in.</summary>
public sealed record AcceptInviteCommand(string? Token, string? Name, string? Password) : IRequest<Result<AuthSession>>, IAllowedWhenReadOnly;

public sealed record OpenResetQuery(string? Token) : IRequest<Result<OpenResetDto>>;

/// <summary>Another password for whoever the link was made for, then signs in. Every other session ends.</summary>
public sealed record ResetPasswordCommand(string? Token, string? Password) : IRequest<Result<AuthSession>>, IAllowedWhenReadOnly;

public sealed class AcceptInviteCommandValidator : AbstractValidator<AcceptInviteCommand>
{
    public AcceptInviteCommandValidator()
    {
        RuleFor(c => c.Name).NotEmpty().MaximumLength(FieldLengths.Name);
        RuleFor(c => c.Password).NotEmpty().MaximumLength(AuthLimits.PasswordMaxLength);
    }
}

public sealed class ResetPasswordCommandValidator : AbstractValidator<ResetPasswordCommand>
{
    public ResetPasswordCommandValidator() => RuleFor(c => c.Password).NotEmpty().MaximumLength(AuthLimits.PasswordMaxLength);
}

public sealed class TeamLinkHandlers(ITeamLinks links, AuthSessionFactory sessions) :
    IRequestHandler<OpenInviteQuery, Result<OpenInviteDto>>,
    IRequestHandler<AcceptInviteCommand, Result<AuthSession>>,
    IRequestHandler<OpenResetQuery, Result<OpenResetDto>>,
    IRequestHandler<ResetPasswordCommand, Result<AuthSession>>
{
    public Task<Result<OpenInviteDto>> Handle(OpenInviteQuery request, CancellationToken cancellationToken) =>
        links.OpenInviteAsync(request.Token, cancellationToken);

    public async Task<Result<AuthSession>> Handle(AcceptInviteCommand request, CancellationToken cancellationToken) =>
        await StartAsync(await links.AcceptInviteAsync(request.Token, request.Name!.Trim(), request.Password!, cancellationToken), cancellationToken);

    public Task<Result<OpenResetDto>> Handle(OpenResetQuery request, CancellationToken cancellationToken) =>
        links.OpenResetAsync(request.Token, cancellationToken);

    public async Task<Result<AuthSession>> Handle(ResetPasswordCommand request, CancellationToken cancellationToken) =>
        await StartAsync(await links.ResetPasswordAsync(request.Token, request.Password!, cancellationToken), cancellationToken);

    private async Task<Result<AuthSession>> StartAsync(Result<AuthUser> user, CancellationToken cancellationToken) =>
        user.IsFailure ? user.Error! : await sessions.StartAsync(user.Value, cancellationToken);
}

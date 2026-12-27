using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Team;

/// <summary>Somebody on the team. What only a manager sees is null for a member.</summary>
/// <param name="Customers">Companies, and people without one, they are in charge of.</param>
/// <param name="ResetLinkExpiresUtc">An open link to choose another password; null when there is none.</param>
public sealed record TeamPersonDto(
    Guid Id, string Name, string Role, string? Email = null, int? Customers = null, int? OpenTasks = null, DateTime? ResetLinkExpiresUtc = null);

/// <summary>An invite nobody used yet. Never its link: that is shown once, when it is made.</summary>
public sealed record InviteDto(Guid Id, string Email, string Role, string? InvitedBy, DateTime ExpiresUtc, bool IsExpired);

/// <param name="Invites">Null for a member.</param>
/// <param name="Left">People who were removed and can be brought back. Null for a member.</param>
public sealed record TeamPageDto(IReadOnlyList<TeamPersonDto> People, IReadOnlyList<InviteDto>? Invites, IReadOnlyList<TeamPersonDto>? Left, int MaxPeople);

/// <param name="Token">What makes the link work. Only in this answer; nowhere else, and not stored.</param>
public sealed record InviteLinkDto(InviteDto Invite, string Token);

/// <param name="Token">As in <see cref="InviteLinkDto"/>.</param>
public sealed record ResetLinkDto(string Name, string Email, DateTime ExpiresUtc, string Token);

/// <summary>Who is on the team. Anybody may ask; a member gets names and roles only.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetTeamQuery : IRequest<Result<TeamPageDto>>;

[RequiresModule(AccountModules.CustomerManagement)]
[ManagerOnly("invite people")]
public sealed record InviteCommand(string? Email, string? Role) : IRequest<Result<InviteLinkDto>>, IMutatingCommand;

[RequiresModule(AccountModules.CustomerManagement)]
[ManagerOnly("invite people")]
public sealed record RenewInviteCommand(Guid Id) : IRequest<Result<InviteLinkDto>>, IMutatingCommand;

[RequiresModule(AccountModules.CustomerManagement)]
[ManagerOnly("cancel an invite")]
public sealed record CancelInviteCommand(Guid Id) : IRequest<Result>, IMutatingCommand;

[RequiresModule(AccountModules.CustomerManagement)]
[ManagerOnly("change roles")]
public sealed record ChangeRoleCommand(Guid UserId, string? Role) : IRequest<Result>, IMutatingCommand;

/// <param name="GiveToUserId">Who gets their customers and open tasks; null for nobody.</param>
[RequiresModule(AccountModules.CustomerManagement)]
[ManagerOnly("remove somebody from the team")]
public sealed record RemoveFromTeamCommand(Guid UserId, Guid? GiveToUserId) : IRequest<Result>, IMutatingCommand;

[RequiresModule(AccountModules.CustomerManagement)]
[ManagerOnly("bring somebody back")]
public sealed record BringBackCommand(Guid UserId) : IRequest<Result>, IMutatingCommand;

[RequiresModule(AccountModules.CustomerManagement)]
[ManagerOnly("make a link for a new password")]
public sealed record CreateResetLinkCommand(Guid UserId) : IRequest<Result<ResetLinkDto>>, IMutatingCommand;

[RequiresModule(AccountModules.CustomerManagement)]
[ManagerOnly("cancel a link for a new password")]
public sealed record CancelResetLinkCommand(Guid UserId) : IRequest<Result>, IMutatingCommand;

public sealed class InviteCommandValidator : AbstractValidator<InviteCommand>
{
    public InviteCommandValidator()
    {
        RuleFor(c => c.Email).Cascade(CascadeMode.Stop).RequiredText(FieldLengths.Email)
            .Must(v => Domain.Email.HeaderText.IsAddress(v!.Trim())).WithMessage("Write an email address such as name@example.com.");
        RuleFor(c => c.Role).KnownRole();
    }
}

public sealed class ChangeRoleCommandValidator : AbstractValidator<ChangeRoleCommand>
{
    public ChangeRoleCommandValidator() => RuleFor(c => c.Role).KnownRole();
}

public sealed class RemoveFromTeamCommandValidator : AbstractValidator<RemoveFromTeamCommand>
{
    public RemoveFromTeamCommandValidator() => RuleFor(c => c.GiveToUserId).OptionalId();
}

internal static class RoleRules
{
    public static IRuleBuilderOptions<T, string?> KnownRole<T>(this IRuleBuilder<T, string?> rule) =>
        rule.Must(r => UserRoles.All.Contains(r)).WithMessage("Choose a role.");
}

public sealed class TeamAdminHandlers(ITenantContext tenant, IUserAccess access, ITeamAdmin team) :
    IRequestHandler<GetTeamQuery, Result<TeamPageDto>>,
    IRequestHandler<InviteCommand, Result<InviteLinkDto>>,
    IRequestHandler<RenewInviteCommand, Result<InviteLinkDto>>,
    IRequestHandler<CancelInviteCommand, Result>,
    IRequestHandler<ChangeRoleCommand, Result>,
    IRequestHandler<RemoveFromTeamCommand, Result>,
    IRequestHandler<BringBackCommand, Result>,
    IRequestHandler<CreateResetLinkCommand, Result<ResetLinkDto>>,
    IRequestHandler<CancelResetLinkCommand, Result>
{
    public async Task<Result<TeamPageDto>> Handle(GetTeamQuery request, CancellationToken cancellationToken) =>
        await team.GetAsync(everything: await access.IsManagerAsync(tenant, cancellationToken), cancellationToken);

    public Task<Result<InviteLinkDto>> Handle(InviteCommand request, CancellationToken cancellationToken) =>
        team.InviteAsync(request.Email!.Trim(), request.Role!, cancellationToken);

    public Task<Result<InviteLinkDto>> Handle(RenewInviteCommand request, CancellationToken cancellationToken) =>
        team.RenewInviteAsync(request.Id, cancellationToken);

    public async Task<Result> Handle(CancelInviteCommand request, CancellationToken cancellationToken) =>
        Done(await team.CancelInviteAsync(request.Id, cancellationToken));

    public async Task<Result> Handle(ChangeRoleCommand request, CancellationToken cancellationToken) =>
        Done(await team.ChangeRoleAsync(request.UserId, request.Role!, cancellationToken));

    public async Task<Result> Handle(RemoveFromTeamCommand request, CancellationToken cancellationToken) =>
        Done(await team.RemoveAsync(request.UserId, request.GiveToUserId, cancellationToken));

    public async Task<Result> Handle(BringBackCommand request, CancellationToken cancellationToken) =>
        Done(await team.BringBackAsync(request.UserId, cancellationToken));

    public Task<Result<ResetLinkDto>> Handle(CreateResetLinkCommand request, CancellationToken cancellationToken) =>
        team.CreateResetLinkAsync(request.UserId, cancellationToken);

    public async Task<Result> Handle(CancelResetLinkCommand request, CancellationToken cancellationToken) =>
        Done(await team.CancelResetLinkAsync(request.UserId, cancellationToken));

    private static Result Done(Result<bool> result) => result.IsSuccess ? Result.Success() : result.Error!;
}

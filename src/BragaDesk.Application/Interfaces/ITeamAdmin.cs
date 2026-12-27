using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Auth;
using BragaDesk.Application.Features.Team;

namespace BragaDesk.Application.Interfaces;

/// <summary>
/// Who is on the team: people, invites and reset links of the account in the token. Every change waits for its turn in the
/// account and then checks again that the caller is still a manager, so two managers at the same moment can't undo each
/// other's rules (at least one manager, at most <c>TeamLimits.MaxPeople</c> people).
/// </summary>
public interface ITeamAdmin
{
    /// <param name="everything">False: names and roles only.</param>
    Task<TeamPageDto> GetAsync(bool everything, CancellationToken cancellationToken);

    Task<Result<InviteLinkDto>> InviteAsync(string email, string role, CancellationToken cancellationToken);

    /// <summary>Another link for the same invite. The old one stops working.</summary>
    Task<Result<InviteLinkDto>> RenewInviteAsync(Guid inviteId, CancellationToken cancellationToken);

    Task<Result<bool>> CancelInviteAsync(Guid inviteId, CancellationToken cancellationToken);

    Task<Result<bool>> ChangeRoleAsync(Guid userId, string role, CancellationToken cancellationToken);

    /// <summary>
    /// Deactivates the user, ends their sessions, disconnects their mailbox and gives away their customers and open tasks: all of
    /// it, or nothing.
    /// </summary>
    Task<Result<bool>> RemoveAsync(Guid userId, Guid? giveToUserId, CancellationToken cancellationToken);

    Task<Result<bool>> BringBackAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>For a member who forgot their password. An earlier link for them stops working.</summary>
    Task<Result<ResetLinkDto>> CreateResetLinkAsync(Guid userId, CancellationToken cancellationToken);

    Task<Result<bool>> CancelResetLinkAsync(Guid userId, CancellationToken cancellationToken);
}

/// <summary>
/// The same links from the other side: whoever has one is not signed in. A link that expired, was used or cancelled, or never
/// existed always gets the same <see cref="AuthErrors.LinkNotValid"/>. Account, email and role come from the link.
/// </summary>
public interface ITeamLinks
{
    Task<Result<OpenInviteDto>> OpenInviteAsync(string? token, CancellationToken cancellationToken);

    /// <summary>Creates the user and uses up the link, both or neither. Of two at the same moment only one joins.</summary>
    Task<Result<AuthUser>> AcceptInviteAsync(string? token, string name, string password, CancellationToken cancellationToken);

    Task<Result<OpenResetDto>> OpenResetAsync(string? token, CancellationToken cancellationToken);

    /// <summary>Sets the password, ends every session and lifts a lockout.</summary>
    Task<Result<AuthUser>> ResetPasswordAsync(string? token, string password, CancellationToken cancellationToken);
}

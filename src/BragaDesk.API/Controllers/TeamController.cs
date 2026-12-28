using BragaDesk.API.Common;
using BragaDesk.Application.Features.Team;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BragaDesk.API.Controllers;

/// <summary>Who is on the team. Everything but the two lists is for managers (403 owner_only). A link is in one answer only, when it is made.</summary>
[ApiController]
[Authorize]
[Route("api/v1/team")]
public sealed class TeamController(IMediator mediator) : ControllerBase
{
    /// <summary>GET /api/v1/team — a member gets names and roles; a manager also emails, open invites and people who left.</summary>
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct) => (await mediator.Send(new GetTeamQuery(), ct)).ToActionResult(this);

    /// <summary>GET /api/v1/team/work — what everybody did in the last days and has to do, and the latest things. Never what was written.</summary>
    [HttpGet("work")]
    public async Task<IActionResult> Work(CancellationToken ct) => (await mediator.Send(new GetTeamWorkQuery(), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/team/invites — sends nothing: the answer has the token for a link that works once, for 7 days.</summary>
    [HttpPost("invites")]
    [ResponseCache(NoStore = true)]
    public async Task<IActionResult> Invite(InviteCommand body, CancellationToken ct) => (await mediator.Send(body, ct)).ToActionResult(this);

    /// <summary>POST /api/v1/team/invites/{id}/new-link — another link; the old one stops working.</summary>
    [HttpPost("invites/{id:guid}/new-link")]
    [ResponseCache(NoStore = true)]
    public async Task<IActionResult> NewLink(Guid id, CancellationToken ct) => (await mediator.Send(new RenewInviteCommand(id), ct)).ToActionResult(this);

    /// <summary>DELETE /api/v1/team/invites/{id}</summary>
    [HttpDelete("invites/{id:guid}")]
    public async Task<IActionResult> CancelInvite(Guid id, CancellationToken ct) => (await mediator.Send(new CancelInviteCommand(id), ct)).ToActionResult(this);

    /// <summary>PUT /api/v1/team/members/{id}/role — 409 last_manager when nobody else would be one.</summary>
    [HttpPut("members/{id:guid}/role")]
    public async Task<IActionResult> ChangeRole(Guid id, RoleBody body, CancellationToken ct) =>
        (await mediator.Send(new ChangeRoleCommand(id, body.Role), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/team/members/{id}/remove — deactivates; their customers and open tasks go to giveToUserId, or to nobody.</summary>
    [HttpPost("members/{id:guid}/remove")]
    public async Task<IActionResult> Remove(Guid id, RemoveBody body, CancellationToken ct) =>
        (await mediator.Send(new RemoveFromTeamCommand(id, body.GiveToUserId), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/team/members/{id}/bring-back — they sign in with their old password.</summary>
    [HttpPost("members/{id:guid}/bring-back")]
    public async Task<IActionResult> BringBack(Guid id, CancellationToken ct) => (await mediator.Send(new BringBackCommand(id), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/team/members/{id}/reset-link — for a member who forgot their password; works once, for 24 hours.</summary>
    [HttpPost("members/{id:guid}/reset-link")]
    [ResponseCache(NoStore = true)]
    public async Task<IActionResult> CreateResetLink(Guid id, CancellationToken ct) => (await mediator.Send(new CreateResetLinkCommand(id), ct)).ToActionResult(this);

    /// <summary>DELETE /api/v1/team/members/{id}/reset-link</summary>
    [HttpDelete("members/{id:guid}/reset-link")]
    public async Task<IActionResult> CancelResetLink(Guid id, CancellationToken ct) => (await mediator.Send(new CancelResetLinkCommand(id), ct)).ToActionResult(this);
}

public sealed record RoleBody(string? Role);

public sealed record RemoveBody(Guid? GiveToUserId);

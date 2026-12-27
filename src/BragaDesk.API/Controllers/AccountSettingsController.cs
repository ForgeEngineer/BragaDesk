using BragaDesk.API.Common;
using BragaDesk.Application.Features.AccountSettings;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BragaDesk.API.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/account/settings")]
public sealed class AccountSettingsController(IMediator mediator) : ControllerBase
{
    /// <summary>GET /api/v1/account/settings — current values plus defaults and allowed ranges. Any signed-in user.</summary>
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct) =>
        (await mediator.Send(new GetAccountSettingsQuery(), ct)).ToActionResult(this);

    /// <summary>GET /api/v1/account/settings/help-numbers — the days, tries and limits the help texts mention.</summary>
    [HttpGet("help-numbers")]
    public async Task<IActionResult> GetHelpNumbers(CancellationToken ct) =>
        (await mediator.Send(new GetHelpNumbersQuery(), ct)).ToActionResult(this);

    /// <summary>PUT /api/v1/account/settings — managers only (403 owner_only).</summary>
    [HttpPut]
    public async Task<IActionResult> Update(UpdateAccountSettingsCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToActionResult(this);
}

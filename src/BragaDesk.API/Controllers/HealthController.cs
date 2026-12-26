using BragaDesk.Application.Features.Health.Queries.GetHealth;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BragaDesk.API.Controllers;

[ApiController]
[AllowAnonymous]
[Route("health")]
public sealed class HealthController(IMediator mediator) : ControllerBase
{
    /// <summary>200 when the database accepts a connection, 503 otherwise. No side effects.</summary>
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct) =>
        (await mediator.Send(new GetHealthQuery(), ct)).Value is var health && health.IsHealthy
            ? Ok(health)
            : StatusCode(StatusCodes.Status503ServiceUnavailable, health);
}

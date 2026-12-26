using BragaDesk.API.Common;
using BragaDesk.API.Options;
using BragaDesk.Application.Features.Email;
using BragaDesk.Application.Features.Replies;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace BragaDesk.API.Controllers;

/// <summary>The signed-in user's own mailbox. The password goes in and never comes out.</summary>
[ApiController]
[Authorize]
[Route("api/v1/mailbox")]
public sealed class MailboxController(IMediator mediator) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken ct) => (await mediator.Send(new GetMailboxQuery(), ct)).ToActionResult(this);

    /// <summary>GET /api/v1/mailbox/suggestion?email= — the usual servers for an address. 422 when it isn't one.</summary>
    [HttpGet("suggestion")]
    public async Task<IActionResult> Suggest([FromQuery] string? email, CancellationToken ct) =>
        (await mediator.Send(new SuggestMailServersQuery(email), ct)).ToActionResult(this);

    /// <summary>PUT /api/v1/mailbox — no password keeps the saved one, for the same username and servers. 409 mail_not_set_up.</summary>
    [HttpPut]
    public async Task<IActionResult> Save(SaveMailboxCommand body, CancellationToken ct) => (await mediator.Send(body, ct)).ToActionResult(this);

    /// <summary>DELETE /api/v1/mailbox?deleteMessages=false — deletes the saved password, and what the saved messages say when asked to.</summary>
    [HttpDelete]
    public async Task<IActionResult> Disconnect([FromQuery] bool deleteMessages, CancellationToken ct) =>
        (await mediator.Send(new DisconnectMailboxCommand(deleteMessages), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/mailbox/check — looks for replies now. 200 with <c>checkProblem</c> when the server didn't answer. 409 no_incoming_mail.</summary>
    [HttpPost("check")]
    [EnableRateLimiting(RateLimitingOptions.MailPolicy)]
    public async Task<IActionResult> Check(CancellationToken ct) => (await mediator.Send(new CheckMailboxCommand(), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/mailbox/test — 200 with each part in plain words, also when one doesn't work.</summary>
    [HttpPost("test")]
    [EnableRateLimiting(RateLimitingOptions.MailPolicy)]
    public async Task<IActionResult> Test(CancellationToken ct) => (await mediator.Send(new TestMailboxCommand(), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/mailbox/test-email — one email to the user's own address.</summary>
    [HttpPost("test-email")]
    [EnableRateLimiting(RateLimitingOptions.MailPolicy)]
    public async Task<IActionResult> TestEmail(SendTestEmailCommand body, CancellationToken ct) => (await mediator.Send(body, ct)).ToActionResult(this);
}

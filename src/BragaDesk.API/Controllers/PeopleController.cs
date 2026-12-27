using BragaDesk.API.Common;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.People;
using BragaDesk.Application.Features.People.Commands;
using BragaDesk.Application.Features.People.Queries.GetPeople;
using BragaDesk.Application.Features.People.Queries.GetPersonById;
using BragaDesk.Application.Features.People.Queries.GetPersonTags;
using BragaDesk.Application.Features.Team;
using BragaDesk.Domain.Enums;
using BragaDesk.Application.Features.Messages;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BragaDesk.API.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/people")]
public sealed class PeopleController(IMediator mediator) : ControllerBase
{
    /// <summary>GET /api/v1/people?search=&amp;status=&amp;companyId=&amp;source=&amp;tag=&amp;doNotContact= (status and doNotContact are effective values)</summary>
    [HttpGet]
    public async Task<IActionResult> GetPeople([FromQuery] PaginationRequest paging, [FromQuery] PersonListFilter filter, CancellationToken ct) =>
        (await mediator.Send(new GetPeopleQuery(paging, filter), ct)).ToActionResult(this);

    /// <summary>GET /api/v1/people/tags — tags of the people matching the same search and filters as the list, with counts, most used first.</summary>
    [HttpGet("tags")]
    public async Task<IActionResult> GetTags([FromQuery] string? search, [FromQuery] PersonListFilter filter, CancellationToken ct) =>
        (await mediator.Send(new GetPersonTagsQuery(search, filter), ct)).ToActionResult(this);

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct) =>
        (await mediator.Send(new GetPersonByIdQuery(id), ct)).ToActionResult(this);

    [HttpPost]
    public async Task<IActionResult> Create(CreatePersonCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToCreatedResult(this, p => $"/api/v1/people/{p.Id}");

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpdatePersonRequest body, CancellationToken ct) =>
        (await mediator.Send(new UpdatePersonCommand(id, body.Name, body.Title, body.Email, body.Phone, body.LinkedInUrl, body.Source), ct)).ToActionResult(this);

    /// <summary>PUT /api/v1/people/{id}/company — move to (or into) a company.</summary>
    [HttpPut("{id:guid}/company")]
    public async Task<IActionResult> MoveToCompany(Guid id, MoveToCompanyRequest body, CancellationToken ct) =>
        (await mediator.Send(new MovePersonToCompanyCommand(id, body.CompanyId), ct)).ToActionResult(this);

    /// <summary>DELETE /api/v1/people/{id}/company — remove from their company.</summary>
    [HttpDelete("{id:guid}/company")]
    public async Task<IActionResult> RemoveFromCompany(Guid id, CancellationToken ct) =>
        (await mediator.Send(new RemovePersonFromCompanyCommand(id), ct)).ToActionResult(this);

    /// <summary>PUT /api/v1/people/{id}/status — 422 status_from_company when the person has a company.</summary>
    [HttpPut("{id:guid}/status")]
    public async Task<IActionResult> ChangeStatus(Guid id, StatusRequest body, CancellationToken ct) =>
        (await mediator.Send(new ChangePersonStatusCommand(id, body.Status), ct)).ToActionResult(this);

    [HttpPut("{id:guid}/do-not-contact")]
    public async Task<IActionResult> SetDoNotContact(Guid id, DoNotContactRequest body, CancellationToken ct) =>
        (await mediator.Send(new SetPersonDoNotContactCommand(id, body.DoNotContact), ct)).ToActionResult(this);

    [HttpPut("{id:guid}/tags")]
    public async Task<IActionResult> SetTags(Guid id, TagsRequest body, CancellationToken ct) =>
        (await mediator.Send(new SetPersonTagsCommand(id, body.Tags), ct)).ToActionResult(this);

    /// <summary>PUT /api/v1/people/{id}/in-charge — as for a company; 422 in_charge_from_company when the person has one.</summary>
    [HttpPut("{id:guid}/in-charge")]
    public async Task<IActionResult> PutInCharge(Guid id, InChargeRequest body, CancellationToken ct) =>
        (await mediator.Send(new PutInChargeOfPersonCommand(id, body.UserId), ct)).ToActionResult(this);

    /// <summary>GET /api/v1/people/{id}/observation — what the user noticed about them, for {Observation} in a message.</summary>
    [HttpGet("{id:guid}/observation")]
    public async Task<IActionResult> GetObservation(Guid id, CancellationToken ct) =>
        (await mediator.Send(new GetObservationQuery(null, id), ct)).ToActionResult(this);

    /// <summary>PUT /api/v1/people/{id}/observation — another text is new and unused; blank removes it. 422 observation_from_company.</summary>
    [HttpPut("{id:guid}/observation")]
    public async Task<IActionResult> WriteObservation(Guid id, ObservationRequest body, CancellationToken ct) =>
        (await mediator.Send(new WriteObservationCommand(null, id, body.Text), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/people/{id}/observation/still-true — as if written today.</summary>
    [HttpPost("{id:guid}/observation/still-true")]
    public async Task<IActionResult> RenewObservation(Guid id, CancellationToken ct) =>
        (await mediator.Send(new RenewObservationCommand(null, id), ct)).ToActionResult(this);

    /// <summary>DELETE /api/v1/people/{id} — soft delete; 409 has_dependents while linked to open deals.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) =>
        (await mediator.Send(new DeletePersonCommand(id), ct)).ToActionResult(this);
}

public sealed record UpdatePersonRequest(
    string? Name, string? Title, string? Email, string? Phone, string? LinkedInUrl, Source Source);

public sealed record MoveToCompanyRequest(Guid CompanyId);

using BragaDesk.API.Common;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Companies.Commands.ChangeCompanyStatus;
using BragaDesk.Application.Features.Companies.Commands.CreateCompany;
using BragaDesk.Application.Features.Companies.Commands.DeleteCompany;
using BragaDesk.Application.Features.Companies.Commands.SetCompanyDoNotContact;
using BragaDesk.Application.Features.Companies.Commands.SetCompanyTags;
using BragaDesk.Application.Features.Companies.Commands.SetPrimaryContact;
using BragaDesk.Application.Features.Companies.Commands.UpdateCompany;
using BragaDesk.Application.Features.Companies.Queries.GetCompanies;
using BragaDesk.Application.Features.Companies.Queries.GetCompanyById;
using BragaDesk.Application.Features.Companies.Queries.GetCompanyTags;
using BragaDesk.Application.Features.Companies.Queries.GetCompanyTimeline;
using BragaDesk.Application.Features.Companies.Queries.GetCompanyViewCounts;
using BragaDesk.Domain.Enums;
using BragaDesk.Application.Features.Messages;
using BragaDesk.Application.Features.Team;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BragaDesk.API.Controllers;

[ApiController]
[Authorize]
[Route("api/v1/companies")]
public sealed class CompaniesController(IMediator mediator) : ControllerBase
{
    /// <summary>GET /api/v1/companies?page=1&amp;pageSize=25&amp;search=&amp;sortBy=name|updatedUtc|createdUtc|bestContact&amp;sortDescending=false&amp;status=&amp;source=&amp;tag=a&amp;tag=b&amp;doNotContact=&amp;reachable=&amp;view=neverContacted|waitingOnReply|activeDeal|customers</summary>
    [HttpGet]
    public async Task<IActionResult> GetCompanies([FromQuery] PaginationRequest paging, [FromQuery] CompanyListFilter filter, CancellationToken ct) =>
        (await mediator.Send(new GetCompaniesQuery(paging, filter), ct)).ToActionResult(this);

    /// <summary>GET /api/v1/companies/view-counts — companies in each preset view, under the same search and filters as the list.</summary>
    [HttpGet("view-counts")]
    public async Task<IActionResult> GetViewCounts([FromQuery] string? search, [FromQuery] CompanyListFilter filter, CancellationToken ct) =>
        (await mediator.Send(new GetCompanyViewCountsQuery(search, filter), ct)).ToActionResult(this);

    /// <summary>GET /api/v1/companies/tags — tags of the companies matching the same search and filters as the list, with counts, most used first.</summary>
    [HttpGet("tags")]
    public async Task<IActionResult> GetTags([FromQuery] string? search, [FromQuery] CompanyListFilter filter, CancellationToken ct) =>
        (await mediator.Send(new GetCompanyTagsQuery(search, filter), ct)).ToActionResult(this);

    /// <summary>GET /api/v1/companies/{id} — the company plus counts of people, open deals and open tasks.</summary>
    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct) =>
        (await mediator.Send(new GetCompanyByIdQuery(id), ct)).ToActionResult(this);

    /// <summary>GET /api/v1/companies/{id}/timeline — activities of the company, its people and its deals, newest first.</summary>
    [HttpGet("{id:guid}/timeline")]
    public async Task<IActionResult> GetTimeline(Guid id, [FromQuery] PaginationRequest paging, CancellationToken ct) =>
        (await mediator.Send(new GetCompanyTimelineQuery(id, paging), ct)).ToActionResult(this);

    [HttpPost]
    public async Task<IActionResult> Create(CreateCompanyCommand body, CancellationToken ct) =>
        (await mediator.Send(body, ct)).ToCreatedResult(this, c => $"/api/v1/companies/{c.Id}");

    /// <summary>PUT /api/v1/companies/{id} — name and contact details (blank optional values clear the field).</summary>
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, UpdateCompanyRequest body, CancellationToken ct) =>
        (await mediator.Send(new UpdateCompanyCommand(id, body.Name, body.Website, body.Phone, body.Email, body.Industry, body.City, body.State, body.Source, body.ZipCode), ct)).ToActionResult(this);

    [HttpPut("{id:guid}/status")]
    public async Task<IActionResult> ChangeStatus(Guid id, StatusRequest body, CancellationToken ct) =>
        (await mediator.Send(new ChangeCompanyStatusCommand(id, body.Status), ct)).ToActionResult(this);

    [HttpPut("{id:guid}/do-not-contact")]
    public async Task<IActionResult> SetDoNotContact(Guid id, DoNotContactRequest body, CancellationToken ct) =>
        (await mediator.Send(new SetCompanyDoNotContactCommand(id, body.DoNotContact), ct)).ToActionResult(this);

    [HttpPut("{id:guid}/tags")]
    public async Task<IActionResult> SetTags(Guid id, TagsRequest body, CancellationToken ct) =>
        (await mediator.Send(new SetCompanyTagsCommand(id, body.Tags), ct)).ToActionResult(this);

    /// <summary>PUT /api/v1/companies/{id}/primary-contact — 422 person_not_in_company unless the person belongs to the company.</summary>
    [HttpPut("{id:guid}/primary-contact")]
    public async Task<IActionResult> SetPrimaryContact(Guid id, PrimaryContactRequest body, CancellationToken ct) =>
        (await mediator.Send(new SetPrimaryContactCommand(id, body.PersonId), ct)).ToActionResult(this);

    /// <summary>PUT /api/v1/companies/{id}/in-charge — a user of the account, or null for nobody. 404 for anybody else.</summary>
    [HttpPut("{id:guid}/in-charge")]
    public async Task<IActionResult> PutInCharge(Guid id, InChargeRequest body, CancellationToken ct) =>
        (await mediator.Send(new PutInChargeOfCompanyCommand(id, body.UserId), ct)).ToActionResult(this);

    /// <summary>GET /api/v1/companies/{id}/observation — what the user noticed about them, for {Observation} in a message.</summary>
    [HttpGet("{id:guid}/observation")]
    public async Task<IActionResult> GetObservation(Guid id, CancellationToken ct) =>
        (await mediator.Send(new GetObservationQuery(id, null), ct)).ToActionResult(this);

    /// <summary>PUT /api/v1/companies/{id}/observation — another text is new and unused; blank removes it.</summary>
    [HttpPut("{id:guid}/observation")]
    public async Task<IActionResult> WriteObservation(Guid id, ObservationRequest body, CancellationToken ct) =>
        (await mediator.Send(new WriteObservationCommand(id, null, body.Text), ct)).ToActionResult(this);

    /// <summary>POST /api/v1/companies/{id}/observation/still-true — as if written today.</summary>
    [HttpPost("{id:guid}/observation/still-true")]
    public async Task<IActionResult> RenewObservation(Guid id, CancellationToken ct) =>
        (await mediator.Send(new RenewObservationCommand(id, null), ct)).ToActionResult(this);

    /// <summary>DELETE /api/v1/companies/{id} — soft delete; 409 has_dependents while it has people or open deals.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct) =>
        (await mediator.Send(new DeleteCompanyCommand(id), ct)).ToActionResult(this);
}

public sealed record UpdateCompanyRequest(
    string? Name, string? Website, string? Phone, string? Email, string? Industry, string? City, string? State, Source Source, string? ZipCode = null);

public sealed record StatusRequest(RelationshipStatus Status);

public sealed record DoNotContactRequest(bool DoNotContact);

public sealed record PrimaryContactRequest(Guid PersonId);

public sealed record InChargeRequest(Guid? UserId);

public sealed record TagsRequest(IReadOnlyList<string?>? Tags);

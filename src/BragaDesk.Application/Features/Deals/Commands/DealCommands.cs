using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Deals.Commands;

// ---- Create ----------------------------------------------------------------------------------------------------

/// <summary>
/// Creates an open deal linked to a company, a person or both (at least one). Both ids are ownership-checked:
/// another account's id is a 404 and nothing is saved.
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record CreateDealCommand(
    string? Title,
    Guid? CompanyId,
    Guid? PersonId,
    DealStage Stage = DealStage.New,
    decimal? Value = null,
    DateOnly? ExpiresOn = null,
    DateOnly? ExpectedCloseOn = null,
    string? ProposalUrl = null) : IRequest<Result<DealDto>>, IMutatingCommand;

public sealed class CreateDealCommandValidator : AbstractValidator<CreateDealCommand>
{
    public CreateDealCommandValidator()
    {
        RuleFor(d => d.Title).RequiredText(Deal.TitleMaxLength);
        RuleFor(d => d.CompanyId).OptionalId();
        RuleFor(d => d.PersonId).OptionalId();
        RuleFor(d => d.CompanyId)
            .Must((d, companyId) => companyId is not null || d.PersonId is not null)
            .WithMessage("A deal needs a company or a person.");
        RuleFor(d => d.Stage).Must(DealValidation.IsOpenStage).WithMessage(DealValidation.OpenStageMessage);
        RuleFor(d => d.Value).ValidDealValue();
        RuleFor(d => d.ProposalUrl).ValidProposalUrl();
    }
}

public sealed class CreateDealCommandHandler(
    ITenantContext tenant,
    IDealRepository deals,
    ICompanyRepository companies,
    IPersonRepository people,
    IUnitOfWork uow) : IRequestHandler<CreateDealCommand, Result<DealDto>>
{
    public async Task<Result<DealDto>> Handle(CreateDealCommand request, CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId)
        {
            return CrmErrors.NoAccount;
        }

        if (request.CompanyId is { } companyId && !await companies.ExistsAsync(companyId, cancellationToken))
        {
            return CrmErrors.CompanyNotFound;
        }

        if (request.PersonId is { } personId && !await people.ExistsAsync(personId, cancellationToken))
        {
            return CrmErrors.PersonNotFound;
        }

        var deal = Deal.Create(
            accountId, request.Title!, request.CompanyId, request.PersonId,
            request.Stage, request.Value, request.ExpiresOn, request.ExpectedCloseOn, request.ProposalUrl);

        deals.Add(deal);
        await uow.SaveChangesAsync(cancellationToken);
        return (await deals.GetDtoAsync(deal.Id, cancellationToken))!;
    }
}

// ---- Update ----------------------------------------------------------------------------------------------------

/// <summary>
/// Replaces title, value, expiry, expected close date and proposal link (null clears the optional ones) and who the deal is
/// with. A deal always has a company or a person, so leaving both out keeps the current ones; otherwise both are replaced.
/// A changed id is ownership-checked (404, nothing saved); an unchanged one may point at a record deleted since.
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record UpdateDealCommand(
    Guid Id,
    string? Title,
    decimal? Value,
    DateOnly? ExpiresOn,
    DateOnly? ExpectedCloseOn,
    string? ProposalUrl = null,
    Guid? CompanyId = null,
    Guid? PersonId = null) : IRequest<Result<DealDto>>, IMutatingCommand;

public sealed class UpdateDealCommandValidator : AbstractValidator<UpdateDealCommand>
{
    public UpdateDealCommandValidator()
    {
        RuleFor(d => d.Title).RequiredText(Deal.TitleMaxLength);
        RuleFor(d => d.CompanyId).OptionalId();
        RuleFor(d => d.PersonId).OptionalId();
        RuleFor(d => d.Value).ValidDealValue();
        RuleFor(d => d.ProposalUrl).ValidProposalUrl();
    }
}

public sealed class UpdateDealCommandHandler(
    IDealRepository deals,
    ICompanyRepository companies,
    IPersonRepository people,
    IUnitOfWork uow) : IRequestHandler<UpdateDealCommand, Result<DealDto>>
{
    public async Task<Result<DealDto>> Handle(UpdateDealCommand request, CancellationToken cancellationToken)
    {
        if (await deals.GetAsync(request.Id, cancellationToken) is not { } deal)
        {
            return CrmErrors.DealNotFound;
        }

        if (request.CompanyId is { } companyId && companyId != deal.CompanyId && !await companies.ExistsAsync(companyId, cancellationToken))
        {
            return CrmErrors.CompanyNotFound;
        }

        if (request.PersonId is { } personId && personId != deal.PersonId && !await people.ExistsAsync(personId, cancellationToken))
        {
            return CrmErrors.PersonNotFound;
        }

        if (request.CompanyId is not null || request.PersonId is not null)
        {
            deal.LinkTo(request.CompanyId, request.PersonId);
        }

        deal.Rename(request.Title!);
        deal.SetValue(request.Value);
        deal.SetExpiresOn(request.ExpiresOn);
        deal.SetExpectedCloseOn(request.ExpectedCloseOn);
        deal.SetProposalUrl(request.ProposalUrl);
        await uow.SaveChangesAsync(cancellationToken);
        return (await deals.GetDtoAsync(deal.Id, cancellationToken))!;
    }
}

// ---- Stage changes -----------------------------------------------------------------------------------------------

/// <summary>Moves an open deal to another open stage. A Won/Lost deal is 409 <c>deal_closed</c> (reopen it first).</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record MoveDealStageCommand(Guid Id, DealStage Stage) : IRequest<Result<DealDto>>, IMutatingCommand;

public sealed class MoveDealStageCommandValidator : AbstractValidator<MoveDealStageCommand>
{
    public MoveDealStageCommandValidator() =>
        RuleFor(d => d.Stage).Must(DealValidation.IsOpenStage).WithMessage(DealValidation.OpenStageMessage);
}

public sealed class MoveDealStageCommandHandler(IDealRepository deals, IUnitOfWork uow)
    : IRequestHandler<MoveDealStageCommand, Result<DealDto>>
{
    public async Task<Result<DealDto>> Handle(MoveDealStageCommand request, CancellationToken cancellationToken)
    {
        if (await deals.GetAsync(request.Id, cancellationToken) is not { } deal)
        {
            return CrmErrors.DealNotFound;
        }

        if (!deal.IsOpen)
        {
            return DealErrors.Closed(deal);
        }

        deal.MoveToStage(request.Stage);
        await uow.SaveChangesAsync(cancellationToken);
        return (await deals.GetDtoAsync(deal.Id, cancellationToken))!;
    }
}

[RequiresModule(AccountModules.CustomerManagement)]
public sealed record MarkDealWonCommand(Guid Id) : IRequest<Result<DealDto>>, IMutatingCommand;

public sealed class MarkDealWonCommandHandler(IDealRepository deals, IClock clock, IUnitOfWork uow)
    : IRequestHandler<MarkDealWonCommand, Result<DealDto>>
{
    public async Task<Result<DealDto>> Handle(MarkDealWonCommand request, CancellationToken cancellationToken)
    {
        if (await deals.GetAsync(request.Id, cancellationToken) is not { } deal)
        {
            return CrmErrors.DealNotFound;
        }

        if (!deal.IsOpen)
        {
            return DealErrors.Closed(deal);
        }

        deal.MarkWon(clock.UtcNow);
        await uow.SaveChangesAsync(cancellationToken);
        return (await deals.GetDtoAsync(deal.Id, cancellationToken))!;
    }
}

[RequiresModule(AccountModules.CustomerManagement)]
public sealed record MarkDealLostCommand(Guid Id, string? Reason) : IRequest<Result<DealDto>>, IMutatingCommand;

public sealed class MarkDealLostCommandValidator : AbstractValidator<MarkDealLostCommand>
{
    public MarkDealLostCommandValidator() => RuleFor(d => d.Reason).OptionalText(Deal.LostReasonMaxLength);
}

public sealed class MarkDealLostCommandHandler(IDealRepository deals, IClock clock, IUnitOfWork uow)
    : IRequestHandler<MarkDealLostCommand, Result<DealDto>>
{
    public async Task<Result<DealDto>> Handle(MarkDealLostCommand request, CancellationToken cancellationToken)
    {
        if (await deals.GetAsync(request.Id, cancellationToken) is not { } deal)
        {
            return CrmErrors.DealNotFound;
        }

        if (!deal.IsOpen)
        {
            return DealErrors.Closed(deal);
        }

        deal.MarkLost(clock.UtcNow, request.Reason);
        await uow.SaveChangesAsync(cancellationToken);
        return (await deals.GetDtoAsync(deal.Id, cancellationToken))!;
    }
}

/// <summary>Reopens a Won/Lost deal at an open stage and clears the close details. An open deal is 409 <c>deal_not_closed</c>.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record ReopenDealCommand(Guid Id, DealStage Stage) : IRequest<Result<DealDto>>, IMutatingCommand;

public sealed class ReopenDealCommandValidator : AbstractValidator<ReopenDealCommand>
{
    public ReopenDealCommandValidator() =>
        RuleFor(d => d.Stage).Must(DealValidation.IsOpenStage).WithMessage(DealValidation.OpenStageMessage);
}

public sealed class ReopenDealCommandHandler(IDealRepository deals, IUnitOfWork uow)
    : IRequestHandler<ReopenDealCommand, Result<DealDto>>
{
    public async Task<Result<DealDto>> Handle(ReopenDealCommand request, CancellationToken cancellationToken)
    {
        if (await deals.GetAsync(request.Id, cancellationToken) is not { } deal)
        {
            return CrmErrors.DealNotFound;
        }

        if (deal.IsOpen)
        {
            return Error.Conflict(ErrorCodes.DealNotClosed, "Only a won or lost deal can be reopened.");
        }

        deal.Reopen(request.Stage);
        await uow.SaveChangesAsync(cancellationToken);
        return (await deals.GetDtoAsync(deal.Id, cancellationToken))!;
    }
}

// ---- Delete -------------------------------------------------------------------------------------------------------

/// <summary>Soft-deletes a deal. Its activities and tasks keep their link (history).</summary>
[RequiresModule(AccountModules.CustomerManagement)]
[ManagerOnly("delete a deal")]
public sealed record DeleteDealCommand(Guid Id) : IRequest<Result>, IMutatingCommand;

public sealed class DeleteDealCommandHandler(IDealRepository deals, IClock clock, IUnitOfWork uow)
    : IRequestHandler<DeleteDealCommand, Result>
{
    public async Task<Result> Handle(DeleteDealCommand request, CancellationToken cancellationToken)
    {
        if (await deals.GetAsync(request.Id, cancellationToken) is not { } deal)
        {
            return CrmErrors.DealNotFound;
        }

        deal.MarkDeleted(clock.UtcNow);
        await uow.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

internal static class DealErrors
{
    public static Error Closed(Deal deal) =>
        Error.Conflict(ErrorCodes.DealClosed, $"This deal is {deal.Stage}. Reopen it first.");
}

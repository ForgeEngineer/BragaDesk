using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Activities;

/// <summary>
/// They contacted us and asked not to be contacted. In one save: logs it (Inbound), sets Do Not Contact on the person, or on
/// the company when no person is named or with <see cref="WholeCompany"/>, and closes their open follow-up reminders. Tasks
/// the user wrote stay open.
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record LogOptOutCommand(
    ActivityType Type,
    string? Summary,
    DateTime? OccurredUtc = null,
    Guid? CompanyId = null,
    Guid? PersonId = null,
    Guid? DealId = null,
    bool WholeCompany = false) : IRequest<Result<OptOutDto>>, IMutatingCommand, IActivityFields
{
    public ActivityDirection Direction => ActivityDirection.Inbound;
}

public sealed record OptOutDto(ActivityDto Activity, int ClosedFollowUps);

public sealed class LogOptOutCommandValidator : AbstractValidator<LogOptOutCommand>
{
    public LogOptOutCommandValidator() => ActivityValidation.AddFieldRules(this);
}

public sealed class LogOptOutCommandHandler(
    ActivityBuilder builder,
    IActivityRepository activities,
    ICompanyRepository companies,
    IPersonRepository people,
    ContactOptOut optOut,
    IUnitOfWork uow) : IRequestHandler<LogOptOutCommand, Result<OptOutDto>>
{
    public async Task<Result<OptOutDto>> Handle(LogOptOutCommand request, CancellationToken cancellationToken)
    {
        var built = await builder.BuildAsync(request, cancellationToken);
        if (built.IsFailure)
        {
            return built.Error!;
        }

        var (activity, links) = built.Value;
        var person = links.Person
            ?? (links.Company is null && links.Deal?.PersonId is { } dealPerson ? await people.GetAsync(dealPerson, cancellationToken) : null);
        var companyId = links.Company?.Id ?? person?.CompanyId ?? links.Deal?.CompanyId;
        var company = companyId is { } id && (person is null || request.WholeCompany) ? await companies.GetAsync(id, cancellationToken) : null;

        var closed = await optOut.ApplyAsync(person, company, cancellationToken);
        activities.Add(activity);
        await uow.SaveChangesAsync(cancellationToken);
        return new OptOutDto((await activities.GetDtoAsync(activity.Id, cancellationToken))!, closed.Count);
    }
}

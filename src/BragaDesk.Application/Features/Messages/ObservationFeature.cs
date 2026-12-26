using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Messages;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Messages;

/// <summary>What the user noticed about a company, or about a person without one.</summary>
/// <param name="IsOld">It has to be confirmed ("Still true") before it goes out again.</param>
/// <param name="UsedNote">"You used this on Dec 28 with Andrea."; null while it is unused.</param>
/// <param name="OldNote">"You wrote this on Oct 3."; null while it is recent.</param>
public sealed record ObservationDto(
    string? Text, DateTime? WrittenUtc, DateTime? UsedUtc, string? UsedWith, bool IsOld, string? UsedNote, string? OldNote, int MaxLength)
{
    public static ObservationDto From(ObservedEntity about, DateTime utcNow, string timeZoneId)
    {
        var isOld = about.ObservationWrittenUtc is { } written && ObservationRules.IsOld(written, utcNow, timeZoneId);
        return new ObservationDto(
            about.Observation, about.ObservationWrittenUtc, about.ObservationUsedUtc, about.ObservationUsedWith, isOld,
            about.ObservationUsedUtc is { } used ? ObservationRules.UsedNote(used, about.ObservationUsedWith, utcNow, timeZoneId) : null,
            isOld ? ObservationRules.OldNote(about.ObservationWrittenUtc!.Value, utcNow, timeZoneId) : null,
            ObservationRules.MaxLength);
    }
}

/// <summary>Exactly one of the two: a company, or a person who has none.</summary>
public interface IAboutSomeone
{
    Guid? CompanyId { get; }
    Guid? PersonId { get; }
}

[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetObservationQuery(Guid? CompanyId, Guid? PersonId) : IRequest<Result<ObservationDto>>, IAboutSomeone;

/// <summary>Another text is a new, unused observation with today's date. Blank removes it. Only the user ever writes it.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record WriteObservationCommand(Guid? CompanyId, Guid? PersonId, string? Text)
    : IRequest<Result<ObservationDto>>, IMutatingCommand, IAboutSomeone
{
    public override string ToString() => nameof(WriteObservationCommand);
}

public sealed class WriteObservationCommandValidator : AbstractValidator<WriteObservationCommand>
{
    public WriteObservationCommandValidator() =>
        RuleFor(o => o.Text)
            .OptionalText(ObservationRules.MaxLength)
            .Must(t => t?.IndexOfAny(['{', '}']) is null or < 0).WithMessage("Leave out { and }: they are only for templates.");
}

/// <summary>"Still true": it counts as written today.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record RenewObservationCommand(Guid? CompanyId, Guid? PersonId) : IRequest<Result<ObservationDto>>, IMutatingCommand, IAboutSomeone;

/// <summary>Finds whose observation it is, in the caller's account.</summary>
public sealed class ObservationStore(ITenantContext tenant, IAccountRepository accounts, ICompanyRepository companies, IPersonRepository people, IClock clock, IUnitOfWork uow)
{
    /// <param name="change">Null only reads.</param>
    public async Task<Result<ObservationDto>> RunAsync(IAboutSomeone who, Action<ObservedEntity, DateTime>? change, CancellationToken ct)
    {
        if (tenant.AccountId is not { } accountId || await accounts.GetTimeZoneIdAsync(accountId, ct) is not { } zone)
        {
            return CrmErrors.NoAccount;
        }

        ObservedEntity? about;
        if (who.CompanyId is { } companyId)
        {
            about = await companies.GetAsync(companyId, ct);
        }
        else
        {
            var person = who.PersonId is { } personId ? await people.GetAsync(personId, ct) : null;
            if (person?.CompanyId is not null)
            {
                return MessageErrors.ObservationFromCompany;
            }

            about = person;
        }

        if (about is null)
        {
            return who.CompanyId is null ? CrmErrors.PersonNotFound : CrmErrors.CompanyNotFound;
        }

        if (change is not null)
        {
            change(about, clock.UtcNow);
            await uow.SaveChangesAsync(ct);
        }

        return ObservationDto.From(about, clock.UtcNow, zone);
    }
}

public sealed class GetObservationQueryHandler(ObservationStore store) : IRequestHandler<GetObservationQuery, Result<ObservationDto>>
{
    public Task<Result<ObservationDto>> Handle(GetObservationQuery request, CancellationToken cancellationToken) => store.RunAsync(request, null, cancellationToken);
}

public sealed class WriteObservationCommandHandler(ObservationStore store) : IRequestHandler<WriteObservationCommand, Result<ObservationDto>>
{
    public Task<Result<ObservationDto>> Handle(WriteObservationCommand request, CancellationToken cancellationToken) =>
        store.RunAsync(request, (about, now) => about.WriteObservation(request.Text, now), cancellationToken);
}

public sealed class RenewObservationCommandHandler(ObservationStore store) : IRequestHandler<RenewObservationCommand, Result<ObservationDto>>
{
    public Task<Result<ObservationDto>> Handle(RenewObservationCommand request, CancellationToken cancellationToken) =>
        store.RunAsync(request, (about, now) => about.RenewObservation(now), cancellationToken);
}

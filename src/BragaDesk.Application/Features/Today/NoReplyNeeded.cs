using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Time;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Today;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Today;

/// <param name="DoneUtc">What "Undo" sends back. Null: nothing was changed, because it was answered or settled by somebody already.</param>
public sealed record NoReplyNeededDto(DateTime? DoneUtc);

/// <summary>
/// "No reply needed": what this company, or this person without one, said up to <see cref="MessageId"/> needs no answer
/// (CLAUDE.md §1.34). For the whole account, like an answer. Nothing is sent, and it is no contact.
/// </summary>
/// <param name="MessageId">The last message the user was shown. One written down after it keeps waiting.</param>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record NoReplyNeededCommand(Guid? CompanyId, Guid? PersonId, Guid MessageId) : IRequest<Result<NoReplyNeededDto>>, IMutatingCommand;

public sealed class NoReplyNeededCommandValidator : AbstractValidator<NoReplyNeededCommand>
{
    public NoReplyNeededCommandValidator()
    {
        SnoozeRules.OneSubject(this, c => (c.CompanyId, c.PersonId));
        RuleFor(c => c.MessageId).NotEmpty();
    }
}

/// <summary>"Undo": exactly the messages of that press wait again, whatever was said before it or since.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record UndoNoReplyNeededCommand(Guid? CompanyId, Guid? PersonId, DateTime DoneUtc) : IRequest<Result>, IMutatingCommand;

public sealed class UndoNoReplyNeededCommandValidator : AbstractValidator<UndoNoReplyNeededCommand>
{
    public UndoNoReplyNeededCommandValidator()
    {
        SnoozeRules.OneSubject(this, c => (c.CompanyId, c.PersonId));
        RuleFor(c => c.DoneUtc).NotEmpty();
    }
}

public sealed class NoReplyNeededHandlers(
    SnoozeStore subjects, TodayBuilder builder, IActivityRepository activities, ITeamStore team, ITenantContext tenant, IClock clock, IUnitOfWork uow) :
    IRequestHandler<NoReplyNeededCommand, Result<NoReplyNeededDto>>,
    IRequestHandler<UndoNoReplyNeededCommand, Result>
{
    public Task<Result<NoReplyNeededDto>> Handle(NoReplyNeededCommand request, CancellationToken cancellationToken) =>
        InTurnAsync<NoReplyNeededDto>(request.CompanyId, request.PersonId, async (userId, subject, built) =>
        {
            if (TodayEngine.MessagesUpTo(built.Today, built.Settings, built.Facts, subject, request.MessageId) is not { } covered)
            {
                return Error.NotFound(message: "The message was not found.");
            }

            if (covered.Count == 0)
            {
                // Pressed twice, or in two windows: the same answer, so that "Undo" works in both. What a teammate said is theirs.
                var shown = await activities.GetAsync(request.MessageId, cancellationToken);
                return new NoReplyNeededDto(shown?.NoReplyNeededByUserId == userId ? shown.NoReplyNeededUtc : null);
            }

            var messages = await activities.GetAsync(covered, cancellationToken);
            foreach (var message in messages)
            {
                message.SayNoReplyNeeded(userId, clock.UtcNow);
            }

            await uow.SaveChangesAsync(cancellationToken);
            return new NoReplyNeededDto(messages[0].NoReplyNeededUtc); // as it was saved, so that it is found again
        }, cancellationToken);

    public async Task<Result> Handle(UndoNoReplyNeededCommand request, CancellationToken cancellationToken)
    {
        var done = await InTurnAsync<NoReplyNeededDto>(request.CompanyId, request.PersonId, async (userId, subject, built) =>
        {
            var marked = TodayEngine.MessagesMarkedAt(built.Today, built.Settings, built.Facts, subject, UtcInstant.From(request.DoneUtc));
            foreach (var message in (await activities.GetAsync(marked, cancellationToken)).Where(m => m.NoReplyNeededByUserId == userId))
            {
                message.TakeBackNoReplyNeeded();
            }

            await uow.SaveChangesAsync(cancellationToken);
            return new NoReplyNeededDto(null);
        }, cancellationToken);
        return done.IsSuccess ? Result.Success() : done.Error!;
    }

    // One at a time in the account: two people pressing at once would otherwise both think that they were the first.
    private Task<Result<T>> InTurnAsync<T>(Guid? companyId, Guid? personId, Func<Guid, TodaySubject, BuiltToday, Task<Result<T>>> work, CancellationToken ct) =>
        uow.InTransactionAsync<T>(async () =>
        {
            if (tenant.UserId is not { } userId || tenant.AccountId is null)
            {
                return CrmErrors.NoAccount;
            }

            if (await subjects.CheckAsync(companyId, personId, ct) is { } missing)
            {
                return missing;
            }

            await team.WaitForTurnAsync(ct);
            if (await builder.BuildAsync(ct) is not { } built)
            {
                return CrmErrors.NoAccount;
            }

            var subject = companyId is { } company ? new TodaySubject(TodaySubjectKind.Company, company) : new TodaySubject(TodaySubjectKind.Person, personId!.Value);
            return await work(userId, subject, built);
        }, ct);
}

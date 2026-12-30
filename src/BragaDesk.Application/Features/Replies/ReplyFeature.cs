using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Features.Email;
using BragaDesk.Application.Features.Today;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Email;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Today;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Replies;

/// <summary>Codes are stable.</summary>
public static class ReplyErrors
{
    public const string AlreadyAnsweredCode = "already_answered";

    public static Error NotFound { get; } = Error.NotFound(message: "The message was not found.");

    public static Error AlreadyAnswered { get; } = Error.Conflict(AlreadyAnsweredCode, "This was already answered, or undone.");
}

/// <summary>One message, short: for "Odette at Cobblewick replied" and the list of new ones. Text from outside, never instructions.</summary>
/// <param name="Name">The person we know, else the name they write under, else the address.</param>
/// <param name="Excerpt">The beginning of what they wrote, on one line.</param>
/// <param name="OptedOut">It set Do Not Contact, and that can still be undone.</param>
/// <param name="AddressFails">One of our emails came back because the address doesn't work.</param>
public sealed record ReplyNewsDto(
    Guid Id, MailKind Kind, string Name, string? CompanyName, Guid? CompanyId, Guid? PersonId, string Subject, string Excerpt, DateTime OccurredUtc,
    MailQuestion? Question, bool OptedOut, bool AddressFails, bool IsSeen);

/// <param name="Unseen">All of them, also those not in <paramref name="Items"/>.</param>
public sealed record ReplyNewsListDto(int Unseen, IReadOnlyList<ReplyNewsDto> Items);

/// <param name="Text">What they wrote now.</param>
/// <param name="EarlierText">The older messages quoted with it.</param>
/// <param name="Files">Names only: the files stay in the mailbox.</param>
/// <param name="IsCut">There is more of it in the mailbox.</param>
/// <param name="Contacts">With <see cref="MailQuestion.WhoIsIt"/>: who it can be.</param>
/// <param name="CanReply">False when they are Do Not Contact, or it is not theirs.</param>
/// <param name="Waits">Set while it waits for an answer: what "No reply needed" sends back.</param>
public sealed record ReplyDto(
    ReplyNewsDto About, string? FromName, string? FromAddress, string Text, string? EarlierText, IReadOnlyList<string> Files, bool IsCut, bool IsErased,
    IReadOnlyList<ReplyContactDto> Contacts, bool CanReply, WaitingMessageDto? Waits);

/// <summary>A message on Today, and on whose item: a company's, or that of a person without one.</summary>
public sealed record WaitingMessageDto(Guid? CompanyId, Guid? PersonId, Guid MessageId);

public sealed record ReplyContactDto(Guid? CompanyId, Guid? PersonId, string Name);

/// <summary>The user's own messages with the names of whom they belong to.</summary>
public sealed class ReplyViews(IReplyStore store, ICompanyRepository companies, IPersonRepository people, TodayBuilder today)
{
    public const int ExcerptLength = 160;

    public static string Excerpt(string text)
    {
        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= ExcerptLength)
        {
            return line;
        }

        var end = line.LastIndexOf(' ', ExcerptLength);
        return line[..(end > ExcerptLength / 2 ? end : char.IsHighSurrogate(line[ExcerptLength - 1]) ? ExcerptLength - 1 : ExcerptLength)] + "…";
    }

    public async Task<IReadOnlyList<ReplyNewsDto>> NewsAsync(IReadOnlyList<ReceivedEmail> found, CancellationToken ct)
    {
        var theirs = await people.GetDtosAsync(found.Select(r => r.PersonId).OfType<Guid>().Distinct().ToList(), ct);
        var where = await companies.GetDtosAsync(found.Select(r => r.CompanyId).OfType<Guid>().Distinct().ToList(), ct);
        return found.Select(r =>
        {
            var person = r.PersonId is { } p ? theirs.GetValueOrDefault(p) : null;
            var company = r.CompanyId is { } c ? where.GetValueOrDefault(c) : null;
            return new ReplyNewsDto(
                r.Id, r.Kind, person?.Name ?? r.FromName ?? r.FromAddress ?? company?.Name ?? "Someone", company?.Name, company?.Id, person?.Id,
                r.Subject, Excerpt(r.NewText), r.OccurredUtc, r.Question, r.CanUndoOptOut, r.IsWrongAddress, r.SeenUtc is not null);
        }).ToList();
    }

    public async Task<ReplyDto> FullAsync(ReceivedEmail r, CancellationToken ct)
    {
        var about = (await NewsAsync([r], ct))[0];
        var contacts = new List<ReplyContactDto>();
        if (r is { Question: MailQuestion.WhoIsIt, FromAddress: { } address })
        {
            foreach (var contact in (await store.FindContactsAsync([address], ct))[address])
            {
                var person = contact.PersonId is { } p ? await people.GetAsync(p, ct) : null;
                var company = contact.CompanyId is { } c ? await companies.GetAsync(c, ct) : null;
                contacts.Add(new(contact.CompanyId, contact.PersonId, string.Join(" · ", new[] { person?.Name, company?.Name }.OfType<string>())));
            }
        }

        var quiet = (about.CompanyId is { } id && (await companies.GetAsync(id, ct))?.DoNotContact == true)
            || (about.PersonId is { } pid && (await people.GetAsync(pid, ct))?.DoNotContact == true);
        return new ReplyDto(
            about, r.FromName, r.FromAddress, r.NewText, r.EarlierText, r.Files, r.IsCut, r.ErasedUtc is not null, contacts,
            CanReply: r.Kind is MailKind.Reply or MailKind.Automatic && !quiet && (about.CompanyId ?? about.PersonId) is not null,
            Waits: r is { Kind: MailKind.Reply, ActivityId: { } message } ? await WaitsAsync(message, ct) : null);
    }

    // Decided by the rules of Today, so the window and the list never disagree.
    private async Task<WaitingMessageDto?> WaitsAsync(Guid messageId, CancellationToken ct) =>
        await today.BuildAsync(ct) is { } built && TodayEngine.WaitsFor(built.Today, built.Settings, built.Facts, messageId) is { } subject
            ? subject.Kind == TodaySubjectKind.Company ? new(subject.Id, null, messageId) : new(null, subject.Id, messageId)
            : null;
}

// ---- Check now ----------------------------------------------------------------------------------------------------

/// <summary>"Check now": the same check that runs every few minutes, for the user's own mailbox.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
[NotInDemo(NotInDemoAttribute.NoMailbox)]
public sealed record CheckMailboxCommand : IRequest<Result<MailboxDto>>, IMutatingCommand;

public sealed class CheckMailboxCommandHandler(MailboxReader reader) : IRequestHandler<CheckMailboxCommand, Result<MailboxDto>>
{
    public Task<Result<MailboxDto>> Handle(CheckMailboxCommand request, CancellationToken cancellationToken) => reader.CheckAsync(cancellationToken);
}

// ---- Read ---------------------------------------------------------------------------------------------------------

/// <summary>What the user has not seen yet, and what they have to decide.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetReplyNewsQuery : IRequest<Result<ReplyNewsListDto>>;

public sealed class GetReplyNewsQueryHandler(ITenantContext tenant, IReplyStore store, ReplyViews views) : IRequestHandler<GetReplyNewsQuery, Result<ReplyNewsListDto>>
{
    private const int Most = 20;

    public async Task<Result<ReplyNewsListDto>> Handle(GetReplyNewsQuery request, CancellationToken cancellationToken)
    {
        if (tenant.UserId is not { } userId)
        {
            return CrmErrors.NoAccount;
        }

        var found = await store.GetNewsAsync(userId, Most, cancellationToken);
        return new ReplyNewsListDto(await store.CountUnseenAsync(userId, cancellationToken), await views.NewsAsync(found, cancellationToken));
    }
}

/// <summary>The whole message, for its own user only.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetReplyQuery(Guid Id) : IRequest<Result<ReplyDto>>;

public sealed class GetReplyQueryHandler(ITenantContext tenant, IReplyStore store, ReplyViews views) : IRequestHandler<GetReplyQuery, Result<ReplyDto>>
{
    public async Task<Result<ReplyDto>> Handle(GetReplyQuery request, CancellationToken cancellationToken) =>
        tenant.UserId is { } userId && await store.GetOwnAsync(userId, request.Id, cancellationToken) is { } found
            ? await views.FullAsync(found, cancellationToken)
            : ReplyErrors.NotFound;
}

// ---- Decide -------------------------------------------------------------------------------------------------------

/// <summary>The user opened it, or put the notice away.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record SeeReplyCommand(Guid Id) : IRequest<Result<ReplyDto>>, IMutatingCommand;

/// <summary>"Who is this from?": one of the contacts with that address.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record SetReplyContactCommand(Guid Id, Guid? CompanyId, Guid? PersonId) : IRequest<Result<ReplyDto>>, IMutatingCommand;

/// <summary>"Add this person", or with no name "Not now".</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record AddReplyPersonCommand(Guid Id, string? Name) : IRequest<Result<ReplyDto>>, IMutatingCommand
{
    public override string ToString() => nameof(AddReplyPersonCommand);
}

/// <summary>The answer to "Do they want you to stop writing?".</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record AnswerStopWritingCommand(Guid Id, bool Stop) : IRequest<Result<ReplyDto>>, IMutatingCommand;

/// <summary>"Undo" after Do Not Contact was set by itself, or by the answer above.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record UndoReplyOptOutCommand(Guid Id) : IRequest<Result<ReplyDto>>, IMutatingCommand;

public sealed class SetReplyContactCommandValidator : AbstractValidator<SetReplyContactCommand>
{
    public SetReplyContactCommandValidator()
    {
        RuleFor(q => q.CompanyId).OptionalId();
        RuleFor(q => q.PersonId).OptionalId();
        RuleFor(q => q.CompanyId).Must((q, id) => id is not null || q.PersonId is not null).WithMessage("Choose who it is from.");
    }
}

public sealed class AddReplyPersonCommandValidator : AbstractValidator<AddReplyPersonCommand>
{
    public AddReplyPersonCommandValidator() => RuleFor(q => q.Name).OptionalText(Person.NameMaxLength);
}

public sealed class ReplyDecisionHandlers(
    ITenantContext tenant,
    IReplyStore store,
    ReplyRecorder recorder,
    ReplyViews views,
    ICompanyRepository companies,
    IPersonRepository people,
    ITaskRepository tasks,
    IActivityRepository activities,
    IUnitOfWork uow,
    IClock clock) :
    IRequestHandler<SeeReplyCommand, Result<ReplyDto>>,
    IRequestHandler<SetReplyContactCommand, Result<ReplyDto>>,
    IRequestHandler<AddReplyPersonCommand, Result<ReplyDto>>,
    IRequestHandler<AnswerStopWritingCommand, Result<ReplyDto>>,
    IRequestHandler<UndoReplyOptOutCommand, Result<ReplyDto>>
{
    public Task<Result<ReplyDto>> Handle(SeeReplyCommand request, CancellationToken cancellationToken) =>
        ChangeAsync(request.Id, _ => Task.FromResult<Error?>(null), cancellationToken);

    public Task<Result<ReplyDto>> Handle(SetReplyContactCommand request, CancellationToken cancellationToken) => ChangeAsync(request.Id, async r =>
    {
        if (r is not { Question: MailQuestion.WhoIsIt, FromAddress: { } address })
        {
            return ReplyErrors.AlreadyAnswered;
        }

        // Only one of those that were offered: anyone else, another account's too, is not found.
        var chosen = (await store.FindContactsAsync([address], cancellationToken))[address]
            .Where(c => c.PersonId == request.PersonId && (request.CompanyId is null || c.CompanyId == request.CompanyId)).Take(1).ToList();
        if (chosen.Count == 0)
        {
            return request.PersonId is null ? CrmErrors.CompanyNotFound : CrmErrors.PersonNotFound;
        }

        r.Answered();
        await recorder.SettleAsync(r, chosen[0], isStranger: false, cancellationToken);
        return null;
    }, cancellationToken);

    public Task<Result<ReplyDto>> Handle(AddReplyPersonCommand request, CancellationToken cancellationToken) => ChangeAsync(request.Id, async r =>
    {
        if (r is not { Question: MailQuestion.AddPerson, CompanyId: { } companyId })
        {
            return ReplyErrors.AlreadyAnswered;
        }

        r.Answered();
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            return null;
        }

        if (await companies.GetAsync(companyId, cancellationToken) is not { } company)
        {
            return CrmErrors.CompanyNotFound;
        }

        var person = Person.Create(r.AccountId, request.Name, company.Id, source: Source.Other);
        person.UpdateDetails(request.Name, null, HeaderText.IsAddress(r.FromAddress) ? r.FromAddress : null, null, null, Source.Other);
        people.Add(person);
        r.BelongsTo(company.Id, person.Id);
        if (r.ActivityId is { } id && await activities.GetAsync(id, cancellationToken) is { } activity)
        {
            activity.AttachPerson(person.Id);
        }

        return null;
    }, cancellationToken);

    public Task<Result<ReplyDto>> Handle(AnswerStopWritingCommand request, CancellationToken cancellationToken) => ChangeAsync(request.Id, async r =>
    {
        if (r.Question != MailQuestion.StopWriting)
        {
            return ReplyErrors.AlreadyAnswered;
        }

        r.Answered();
        if (request.Stop)
        {
            await recorder.OptOutAsync(r, cancellationToken);
        }
        else if (r is { PersonId: null, CompanyId: not null, SentEmailId: not null, FromAddress: { } from }
            && !(await store.FindContactsAsync([from], cancellationToken))[from].Any())
        {
            r.Ask(MailQuestion.AddPerson); // the other question about someone new
        }

        return null;
    }, cancellationToken);

    public Task<Result<ReplyDto>> Handle(UndoReplyOptOutCommand request, CancellationToken cancellationToken) => ChangeAsync(request.Id, async r =>
    {
        if (!r.CanUndoOptOut)
        {
            return ReplyErrors.AlreadyAnswered;
        }

        r.UndoOptOut(clock.UtcNow);
        if (r.OptedOutCompanyId is { } c && await companies.GetAsync(c, cancellationToken) is { } company)
        {
            company.SetDoNotContact(false);
        }

        if (r.OptedOutPersonId is { } p && await people.GetAsync(p, cancellationToken) is { } person)
        {
            person.SetDoNotContact(false);
        }

        foreach (var id in r.ClosedTaskIds)
        {
            (await tasks.GetAsync(id, cancellationToken))?.Reopen();
        }

        return null;
    }, cancellationToken);

    // Whatever is decided about a message, it was seen.
    private async Task<Result<ReplyDto>> ChangeAsync(Guid id, Func<ReceivedEmail, Task<Error?>> change, CancellationToken ct)
    {
        if (tenant.UserId is not { } userId || await store.GetOwnAsync(userId, id, ct) is not { } received)
        {
            return ReplyErrors.NotFound;
        }

        return await uow.InTransactionAsync<ReplyDto>(async () =>
        {
            if (await change(received) is { } refusal)
            {
                return refusal;
            }

            received.See(clock.UtcNow);
            await uow.SaveChangesAsync(ct);
            return await views.FullAsync(received, ct);
        }, ct);
    }
}

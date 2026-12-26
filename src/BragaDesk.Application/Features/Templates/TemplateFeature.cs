using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Messages;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Templates;

public sealed record MessageTemplateDto(Guid Id, string Name, MessageChannel Channel, string? Subject, string Body, DateTime CreatedUtc, DateTime UpdatedUtc)
{
    /// <summary>"Use exactly as written": no AI draft from it.</summary>
    public bool UseAsWritten { get; init; }

    /// <summary>It seems to have its own address or opt-out sentence, which the app now adds by itself.</summary>
    public bool HasOwnFooter { get; init; }

    public static MessageTemplateDto From(MessageTemplate t, Account account) =>
        new MessageTemplateDto(t.Id, t.Name, t.Channel, t.Subject, t.Body, t.CreatedUtc, t.UpdatedUtc) { UseAsWritten = t.UseAsWritten }.Noted(account);

    public MessageTemplateDto Noted(Account account) =>
        this with { HasOwnFooter = Channel == MessageChannel.Email && EmailFooter.IsAlreadyIn(Body, account.PostalAddress, account.OptOutSentence) };
}

// ---- Queries ----------------------------------------------------------------------------------------------------

/// <summary>Paged templates, by name; <see cref="Channel"/> keeps only email or only LinkedIn ones.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetTemplatesQuery(PaginationRequest Paging, MessageChannel? Channel = null)
    : IRequest<Result<PagedResult<MessageTemplateDto>>>, IPagedQuery;

public sealed class GetTemplatesQueryValidator : PagedQueryValidator<GetTemplatesQuery>
{
    public GetTemplatesQueryValidator()
        : base(new HashSet<string>(["name"], StringComparer.OrdinalIgnoreCase)) =>
        RuleFor(q => q.Channel).IsInEnum();
}

public sealed class GetTemplatesQueryHandler(ITenantContext tenant, IAccountRepository accounts, IMessageTemplateRepository templates)
    : IRequestHandler<GetTemplatesQuery, Result<PagedResult<MessageTemplateDto>>>
{
    public async Task<Result<PagedResult<MessageTemplateDto>>> Handle(GetTemplatesQuery request, CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId || await accounts.GetAsync(accountId, cancellationToken) is not { } account)
        {
            return PagedResult<MessageTemplateDto>.Empty(request.Paging);
        }

        var page = await templates.GetPagedAsync(request.Channel, request.Paging, cancellationToken);
        return page with { Items = page.Items.Select(t => t.Noted(account)).ToList() };
    }
}

[RequiresModule(AccountModules.CustomerManagement)]
public sealed record GetTemplateByIdQuery(Guid Id) : IRequest<Result<MessageTemplateDto>>;

public sealed class GetTemplateByIdQueryHandler(ITenantContext tenant, IAccountRepository accounts, IMessageTemplateRepository templates) : IRequestHandler<GetTemplateByIdQuery, Result<MessageTemplateDto>>
{
    public async Task<Result<MessageTemplateDto>> Handle(GetTemplateByIdQuery request, CancellationToken cancellationToken) =>
        await templates.GetAsync(request.Id, cancellationToken) is { } template
        && tenant.AccountId is { } accountId && await accounts.GetAsync(accountId, cancellationToken) is { } account
            ? MessageTemplateDto.From(template, account)
            : CrmErrors.TemplateNotFound;
}

/// <summary>
/// A template filled in for someone. Nothing is sent or saved. A placeholder that is still in it has nothing to put there, and
/// the message can't go out like that. What the app adds under an email is not here: see <c>MessageContextDto</c>.
/// </summary>
public sealed record FilledMessageDto(MessageChannel Channel, string? Subject, string Body)
{
    /// <summary>The message still has {Observation}: the user must write that sentence before it can be sent.</summary>
    public bool NeedsObservation => MessageText.Observations(Subject) + MessageText.Observations(Body) > 0;
}

/// <summary>
/// Fills in a template for a company, a person, or a person at their company. Refused (409 <c>do_not_contact</c>) for anyone
/// who is effectively Do Not Contact.
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record FillTemplateQuery(Guid Id, Guid? CompanyId, Guid? PersonId) : IRequest<Result<FilledMessageDto>>;

public sealed class FillTemplateQueryValidator : AbstractValidator<FillTemplateQuery>
{
    public FillTemplateQueryValidator()
    {
        RuleFor(q => q.CompanyId).OptionalId();
        RuleFor(q => q.PersonId).OptionalId();
        RuleFor(q => q.CompanyId)
            .Must((q, companyId) => companyId is not null || q.PersonId is not null)
            .WithMessage("A message needs a company or a person.");
    }
}

public sealed class FillTemplateQueryHandler(MessageRecipients recipients) : IRequestHandler<FillTemplateQuery, Result<FilledMessageDto>>
{
    public async Task<Result<FilledMessageDto>> Handle(FillTemplateQuery request, CancellationToken cancellationToken)
    {
        var found = await recipients.FindAsync(request.Id, request.CompanyId, request.PersonId, cancellationToken);
        return found.IsFailure ? found.Error! : found.Value.Fill(found.Value.Template.Subject, found.Value.Template.Body);
    }
}

/// <summary>A template and who it is for, checked.</summary>
public sealed record MessageRecipient(MessageTemplate Template, MessageContact To)
{
    /// <summary>The names go in, by our code only.</summary>
    public FilledMessageDto Fill(string? subject, string body) =>
        new(Template.Channel, subject is null ? null : MessageText.Fill(subject, To.Values), MessageText.Fill(body, To.Values));
}

/// <summary>Who a message is for, checked: in the caller's account, together, and not Do Not Contact.</summary>
/// <param name="Company">The one asked for, or the person's.</param>
public sealed record MessageContact(Person? Person, Company? Company, Account Account, string MyName)
{
    /// <summary>Whose observation a message to them uses: the company's, or the person's own when they have none.</summary>
    public ObservedEntity Observed => (ObservedEntity?)Company ?? Person ?? throw new InvalidOperationException("A contact is a person or a company.");

    public MessageValues Values => new(Person?.Name, Company?.Name, MyName, Account.Name, Account.WhatWeDo, Account.Website);

    /// <summary>Null while there is no postal address.</summary>
    public string? Footer => EmailFooter.Build(Account.PostalAddress, Account.OptOutSentence);
}

/// <summary>Finds the template and the contact, both in the caller's account. Nobody who is Do Not Contact gets a message.</summary>
public sealed class MessageRecipients(
    ITenantContext tenant,
    IMessageTemplateRepository templates,
    ICompanyRepository companies,
    IPersonRepository people,
    IAccountRepository accounts,
    IIdentityService identity)
{
    public async Task<Result<MessageRecipient>> FindAsync(Guid templateId, Guid? toCompanyId, Guid? toPersonId, CancellationToken cancellationToken)
    {
        if (await templates.GetAsync(templateId, cancellationToken) is not { } template)
        {
            return CrmErrors.TemplateNotFound;
        }

        var contact = await FindContactAsync(toCompanyId, toPersonId, cancellationToken);
        return contact.IsFailure
            ? contact.Error!
            : new MessageRecipient(template, contact.Value);
    }

    /// <summary>The contact alone, for sending an email that needs no template any more.</summary>
    public async Task<Result<MessageContact>> FindContactAsync(Guid? toCompanyId, Guid? toPersonId, CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId || tenant.UserId is not { } userId
            || await accounts.GetAsync(accountId, cancellationToken) is not { } account
            || await identity.FindByIdAsync(userId, cancellationToken) is not { } user)
        {
            return CrmErrors.NoAccount;
        }

        Person? person = null;
        if (toPersonId is { } personId && (person = await people.GetAsync(personId, cancellationToken)) is null)
        {
            return CrmErrors.PersonNotFound;
        }

        Company? company = null;
        if ((toCompanyId ?? person?.CompanyId) is { } companyId
            && (company = await companies.GetAsync(companyId, cancellationToken)) is null)
        {
            return CrmErrors.CompanyNotFound;
        }

        if (person is not null && company is not null && person.CompanyId != company.Id)
        {
            return Error.Rule(ErrorCodes.PersonNotInCompany, "This person is not at that company.");
        }

        if (company?.DoNotContact == true || person?.DoNotContact == true)
        {
            return Error.Conflict(ErrorCodes.DoNotContact, "This contact is marked Do Not Contact, so there is no message to write.");
        }

        return new MessageContact(person, company, account, user.Name);
    }
}

// ---- Commands ---------------------------------------------------------------------------------------------------

public interface ITemplateFields
{
    string? Name { get; }
    MessageChannel Channel { get; }
    string? Subject { get; }
    string? Body { get; }
}

internal static class TemplateValidation
{
    public static void AddFieldRules<T>(AbstractValidator<T> v)
        where T : ITemplateFields
    {
        v.RuleFor(t => t.Name).RequiredText(MessageTemplate.NameMaxLength);
        v.RuleFor(t => t.Channel).IsInEnum();
        v.RuleFor(t => t.Subject).Cascade(CascadeMode.Stop)
            .RequiredText(MessageTemplate.SubjectMaxLength)
            .Must(s => MessageText.Problem(s) is null).WithMessage(t => MessageText.Problem(t.Subject))
            .When(t => t.Channel == MessageChannel.Email);
        v.RuleFor(t => t.Subject)
            .Must(string.IsNullOrWhiteSpace)
            .WithMessage("A LinkedIn message has no subject.")
            .When(t => t.Channel == MessageChannel.LinkedIn);
        v.RuleFor(t => t.Body).Cascade(CascadeMode.Stop)
            .RequiredText(MessageTemplate.BodyMaxLength)
            .Must(b => MessageText.Problem(b) is null).WithMessage(t => MessageText.Problem(t.Body));
    }
}

[RequiresModule(AccountModules.CustomerManagement)]
public sealed record CreateTemplateCommand(string? Name, MessageChannel Channel, string? Subject, string? Body, bool UseAsWritten = false)
    : IRequest<Result<MessageTemplateDto>>, IMutatingCommand, ITemplateFields;

public sealed class CreateTemplateCommandValidator : AbstractValidator<CreateTemplateCommand>
{
    public CreateTemplateCommandValidator() => TemplateValidation.AddFieldRules(this);
}

public sealed class CreateTemplateCommandHandler(ITenantContext tenant, IAccountRepository accounts, IMessageTemplateRepository templates, IClock clock, IUnitOfWork uow)
    : IRequestHandler<CreateTemplateCommand, Result<MessageTemplateDto>>
{
    public async Task<Result<MessageTemplateDto>> Handle(CreateTemplateCommand request, CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId || await accounts.GetAsync(accountId, cancellationToken) is not { } account)
        {
            return CrmErrors.NoAccount;
        }

        var template = MessageTemplate.Create(accountId, request.Name!, request.Channel, request.Subject, request.Body!, request.UseAsWritten);
        template.MarkChecked(clock.UtcNow);
        templates.Add(template);
        await uow.SaveChangesAsync(cancellationToken);
        return MessageTemplateDto.From(template, account);
    }
}

/// <param name="UseAsWritten">Absent: unchanged.</param>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record UpdateTemplateCommand(Guid Id, string? Name, MessageChannel Channel, string? Subject, string? Body, bool? UseAsWritten = null)
    : IRequest<Result<MessageTemplateDto>>, IMutatingCommand, ITemplateFields;

public sealed class UpdateTemplateCommandValidator : AbstractValidator<UpdateTemplateCommand>
{
    public UpdateTemplateCommandValidator() => TemplateValidation.AddFieldRules(this);
}

public sealed class UpdateTemplateCommandHandler(ITenantContext tenant, IAccountRepository accounts, IMessageTemplateRepository templates, IClock clock, IUnitOfWork uow)
    : IRequestHandler<UpdateTemplateCommand, Result<MessageTemplateDto>>
{
    public async Task<Result<MessageTemplateDto>> Handle(UpdateTemplateCommand request, CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId || await accounts.GetAsync(accountId, cancellationToken) is not { } account
            || await templates.GetAsync(request.Id, cancellationToken) is not { } template)
        {
            return CrmErrors.TemplateNotFound;
        }

        template.Update(request.Name!, request.Channel, request.Subject, request.Body!);
        template.SetUseAsWritten(request.UseAsWritten ?? template.UseAsWritten);
        template.MarkChecked(clock.UtcNow);
        await uow.SaveChangesAsync(cancellationToken);
        return MessageTemplateDto.From(template, account);
    }
}

[RequiresModule(AccountModules.CustomerManagement)]
public sealed record DeleteTemplateCommand(Guid Id) : IRequest<Result>, IMutatingCommand;

public sealed class DeleteTemplateCommandHandler(IMessageTemplateRepository templates, IClock clock, IUnitOfWork uow)
    : IRequestHandler<DeleteTemplateCommand, Result>
{
    public async Task<Result> Handle(DeleteTemplateCommand request, CancellationToken cancellationToken)
    {
        if (await templates.GetAsync(request.Id, cancellationToken) is not { } template)
        {
            return CrmErrors.TemplateNotFound;
        }

        template.MarkDeleted(clock.UtcNow);
        await uow.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

/// <summary>"Add starter templates": only for an account that has none (409 <c>templates_exist</c>).</summary>
[RequiresModule(AccountModules.CustomerManagement)]
public sealed record AddStarterTemplatesCommand : IRequest<Result<IReadOnlyList<MessageTemplateDto>>>, IMutatingCommand;

public sealed class AddStarterTemplatesCommandHandler(
    ITenantContext tenant, IAccountRepository accounts, IMessageTemplateRepository templates, IStarterTemplates starters, IUnitOfWork uow)
    : IRequestHandler<AddStarterTemplatesCommand, Result<IReadOnlyList<MessageTemplateDto>>>
{
    public async Task<Result<IReadOnlyList<MessageTemplateDto>>> Handle(AddStarterTemplatesCommand request, CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId || await accounts.GetAsync(accountId, cancellationToken) is not { } account)
        {
            return CrmErrors.NoAccount;
        }

        if (await templates.AnyAsync(cancellationToken))
        {
            return Error.Conflict(ErrorCodes.TemplatesExist, "You already have templates.");
        }

        var added = starters.All.Select(s => MessageTemplate.Create(accountId, s.Name, s.Channel, s.Subject, s.Body)).ToList();
        added.ForEach(templates.Add);
        await uow.SaveChangesAsync(cancellationToken);
        return Result<IReadOnlyList<MessageTemplateDto>>.Success(added.ConvertAll(t => MessageTemplateDto.From(t, account)));
    }
}

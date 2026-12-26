using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Templates;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Application.Interfaces;

/// <summary>Message templates of the current account.</summary>
public interface IMessageTemplateRepository
{
    Task<PagedResult<MessageTemplateDto>> GetPagedAsync(MessageChannel? channel, PaginationRequest paging, CancellationToken cancellationToken);

    /// <summary>The template, tracked for changes; null when not found in the caller's account.</summary>
    Task<MessageTemplate?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task<bool> AnyAsync(CancellationToken cancellationToken);

    void Add(MessageTemplate template);
}

/// <summary>The starter templates, kept as data (<c>SeedData/starter-templates.json</c>).</summary>
public interface IStarterTemplates
{
    IReadOnlyList<StarterTemplate> All { get; }
}

public sealed record StarterTemplate(string Name, MessageChannel Channel, string? Subject, string Body);

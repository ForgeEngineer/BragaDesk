using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Email;
using BragaDesk.Application.Features.Templates;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Application.Features.Replies;

/// <summary>The message someone is answering: always the user's own, and always from the contact they write to.</summary>
public sealed class AnsweredMessages(ITenantContext tenant, IReplyStore store)
{
    // Long conversations: the first ids and the newest say enough, and a header has its limits.
    private const int ReferencesMax = 20;

    /// <summary>Null when <paramref name="id"/> is null: then it is a new message.</summary>
    public async Task<Result<Answering>> FindAsync(Guid? id, MessageContact to, CancellationToken ct)
    {
        if (id is not { } wanted)
        {
            return new Answering(null);
        }

        var found = tenant.UserId is { } userId ? await store.GetOwnAsync(userId, wanted, ct) : null;
        var isTheirs = found is { Kind: MailKind.Reply or MailKind.Automatic }
            && (found.PersonId is { } person ? person == to.Person?.Id : found.CompanyId is { } company && company == to.Company?.Id);
        return isTheirs ? new Answering(found) : ReplyErrors.NotFound;
    }

    /// <summary>Where it came from, which may not be the address we have; for a new message the contact's own.</summary>
    public static EmailRecipient? Address(ReceivedEmail? theirs, MessageContact to)
    {
        var usual = EmailSender.Address(to);
        if (theirs?.FromAddress is not { } from || string.Equals(from, usual?.Address, StringComparison.OrdinalIgnoreCase))
        {
            return usual;
        }

        var name = to.Person?.Name ?? (theirs.FromName is { } own ? string.Join(' ', own.Split([' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)) : null);
        return new EmailRecipient(string.IsNullOrEmpty(name) ? to.Company?.Name ?? from : name, from, name ?? to.Company?.Name ?? from);
    }

    /// <summary>For In-Reply-To. A message without an id of its own can't be named.</summary>
    public static string? IdOf(ReceivedEmail? theirs) => theirs is not null && IsId(theirs.MessageKey) ? theirs.MessageKey : null;

    /// <summary>For References: the conversation so far, and their message last.</summary>
    public static IReadOnlyList<string>? ConversationOf(ReceivedEmail? theirs)
    {
        if (IdOf(theirs) is not { } id)
        {
            return null;
        }

        var before = (theirs!.References ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(r => IsId(r) && r != id).Distinct().ToList();
        return [.. before.Count < ReferencesMax ? before : [before[0], .. before.TakeLast(ReferencesMax - 2)], id];
    }

    // It comes from outside and goes into a header: nothing but one plain id may pass.
    private static bool IsId(string text) => text.Contains('@') && text.All(c => c is > ' ' and < (char)127 and not ('<' or '>' or ',' or ';' or '(' or ')'));
}

/// <param name="Theirs">Null for a new message.</param>
public sealed record Answering(ReceivedEmail? Theirs);

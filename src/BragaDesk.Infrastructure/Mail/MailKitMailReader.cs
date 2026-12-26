using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Email;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using MailKit;
using MailKit.Search;
using MimeKit;

namespace BragaDesk.Infrastructure.Mail;

/// <summary>
/// One signed-in IMAP connection, for reading only: folders are opened with EXAMINE, where the server itself refuses every change,
/// and MailKit asks for content with PEEK, which leaves the "seen" flag alone.
/// </summary>
internal sealed class MailKitMailReader(Func<MailFolderKind, CancellationToken, Task<IMailFolder?>> find) : IMailReader
{
    private IMailFolder? _folder;
    private readonly Dictionary<long, IMessageSummary> _known = [];

    public async Task<MailFolderState?> OpenAsync(MailFolderKind folder, CancellationToken cancellationToken)
    {
        _known.Clear();
        _folder = await find(folder, cancellationToken);
        if (_folder is null)
        {
            return null;
        }

        await _folder.OpenAsync(FolderAccess.ReadOnly, cancellationToken);
        return new MailFolderState(_folder.UidValidity, _folder.UidNext is { } next ? next.Id - 1 : 0);
    }

    public async Task<IReadOnlyList<long>> FindAsync(long afterUid, DateTime? sinceUtc, CancellationToken cancellationToken)
    {
        if (afterUid >= uint.MaxValue)
        {
            return [];
        }

        SearchQuery query = SearchQuery.Uids(new UniqueIdRange(new UniqueId((uint)afterUid + 1), UniqueId.MaxValue));
        if (sinceUtc is { } since)
        {
            // A search knows whole days of the server's own calendar: one more, and the exact time is looked at later.
            query = query.And(SearchQuery.DeliveredAfter(since.AddDays(-1)));
        }

        // "101:*" also finds the last message when there is none after 100.
        return [.. (await Folder.SearchAsync(query, cancellationToken)).Select(u => (long)u.Id).Where(u => u > afterUid).Distinct().Order()];
    }

    public async Task<IReadOnlyList<FoundMail>> ReadHeadersAsync(IReadOnlyList<long> uids, CancellationToken cancellationToken)
    {
        var request = new FetchRequest(MessageSummaryItems.UniqueId | MessageSummaryItems.InternalDate, MailContent.HeaderNames);
        var found = await Folder.FetchAsync(Uids(uids), request, cancellationToken);
        return [.. found.OrderBy(m => m.UniqueId.Id).Select(m => new FoundMail(
            m.UniqueId.Id, m.InternalDate?.UtcDateTime ?? DateTime.UtcNow, MailContent.Headers(m.Headers ?? [])))];
    }

    public async Task<MailText> ReadTextAsync(long uid, CancellationToken cancellationToken)
    {
        if (await StructureAsync(uid, cancellationToken) is not { } message)
        {
            return MailText.Empty; // deleted from the mailbox a moment ago
        }

        // The list of parts says which one is the text and what the files are called, without downloading any of them.
        var (plain, html) = (message.TextBody, message.HtmlBody);
        var text = plain is null ? null : await PartAsync(message, plain, cancellationToken);
        var other = html is not null && (text is null || await IsBlankAsync(text)) ? await PartAsync(message, html, cancellationToken) : null;
        var isPartial = (plain ?? html) is { Octets: > MailContent.MaxBytes };
        return MailContent.Text(text, other, message.Attachments.Select(a => a.FileName ?? "Attached file"), isPartial);
    }

    public async Task<DeliveryReport?> ReadReportAsync(long uid, CancellationToken cancellationToken)
    {
        if (await StructureAsync(uid, cancellationToken) is not { Body: { } body } message)
        {
            return null;
        }

        var parts = Parts(body).ToList();
        if (parts.Find(p => p.ContentType.IsMimeType("message", "delivery-status")) is not { } status)
        {
            return null;
        }

        await using var statusBytes = await Folder.GetStreamAsync(message.UniqueId, status.PartSpecifier, 0, MailContent.MaxBytes, cancellationToken);
        var report = new MessageDeliveryStatus { Content = new MimeContent(await CopyAsync(statusBytes, cancellationToken), EncodingOf(status)) };

        // Of the returned message only its headers: they name it.
        HeaderList? original = null;
        if (parts.Find(p => p.ContentType.IsMimeType("message", "rfc822") || p.ContentType.IsMimeType("message", "global")) is { } returned)
        {
            await using var headers = await Folder.GetStreamAsync(message.UniqueId, returned.PartSpecifier + ".HEADER", 0, MailContent.MaxBytes, cancellationToken);
            original = MailContent.ParseHeaders(headers);
        }
        else if (parts.Find(p => p.ContentType.IsMimeType("text", "rfc822-headers")) is { } only)
        {
            await using var raw = await Folder.GetStreamAsync(message.UniqueId, only.PartSpecifier, 0, MailContent.MaxBytes, cancellationToken);
            using var content = new MimeContent(await CopyAsync(raw, cancellationToken), EncodingOf(only)).Open();
            original = MailContent.ParseHeaders(content);
        }

        return MailContent.Report(report, original);
    }

    private IMailFolder Folder => _folder ?? throw new InvalidOperationException("No folder is open.");

    private static List<UniqueId> Uids(IEnumerable<long> uids) => [.. uids.Select(u => new UniqueId((uint)u))];

    private async Task<IMessageSummary?> StructureAsync(long uid, CancellationToken ct)
    {
        if (!_known.TryGetValue(uid, out var summary))
        {
            summary = (await Folder.FetchAsync(Uids([uid]), MessageSummaryItems.UniqueId | MessageSummaryItems.BodyStructure, ct)).FirstOrDefault(m => m.UniqueId.Id == uid);
            if (summary is not null)
            {
                _known[uid] = summary;
            }
        }

        return summary;
    }

    private async Task<TextPart> PartAsync(IMessageSummary message, BodyPartText part, CancellationToken ct)
    {
        // The only part of a simple message is called "1", or has no number at all.
        var name = string.IsNullOrEmpty(part.PartSpecifier) ? "1" : part.PartSpecifier;
        await using var raw = await Folder.GetStreamAsync(message.UniqueId, name, 0, MailContent.MaxBytes, ct);
        var text = new TextPart(part.ContentType.MediaSubtype) { Content = new MimeContent(await CopyAsync(raw, ct), EncodingOf(part)) };
        if (part.ContentType.Charset is { } charset)
        {
            text.ContentType.Charset = charset;
        }
        else
        {
            text.ContentType.Parameters.Remove("charset");
        }

        return text;
    }

    private static Task<bool> IsBlankAsync(TextPart part) => Task.FromResult(MailContent.Text(part, null, []) is { NewText.Length: 0, EarlierText: null });

    private static async Task<MemoryStream> CopyAsync(Stream from, CancellationToken ct)
    {
        var copy = new MemoryStream();
        await from.CopyToAsync(copy, ct);
        copy.Position = 0;
        return copy;
    }

    private static ContentEncoding EncodingOf(BodyPartBasic part) =>
        MimeKit.Utils.MimeUtils.TryParse(part.ContentTransferEncoding, out ContentEncoding encoding) ? encoding : default;

    private static IEnumerable<BodyPartBasic> Parts(BodyPart part) => part switch
    {
        BodyPartMultipart many => many.BodyParts.SelectMany(Parts),
        BodyPartBasic one => [one],
        _ => [],
    };
}

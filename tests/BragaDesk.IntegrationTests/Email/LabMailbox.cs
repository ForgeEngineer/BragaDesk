using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MimeKit;

namespace BragaDesk.IntegrationTests.Email;

/// <summary>
/// The incoming half of one user's mailbox in <see cref="MailLab"/>. It answers what is needed for reading, and writes down
/// every command, so that a test can prove that nothing in it was changed.
/// </summary>
public sealed partial class LabMailbox
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, List<(uint Uid, DateTime ArrivedUtc, byte[] Raw)>> _folders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["INBOX"] = [], ["Sent Items"] = [], ["Junk"] = [],
    };

    public uint UidValidity { get; set; } = 7;

    /// <summary>Every command after the sign-in, without its tag.</summary>
    public ConcurrentQueue<string> Commands { get; } = new();

    public uint Put(MimeMessage message, string folder = "INBOX", DateTime? arrivedUtc = null)
    {
        using var raw = new MemoryStream();
        var format = FormatOptions.Default.Clone();
        format.NewLineFormat = NewLineFormat.Dos;
        message.WriteTo(format, raw);
        lock (_lock)
        {
            var uid = _folders[folder].Select(m => m.Uid).DefaultIfEmpty(100u).Max() + 1;
            _folders[folder].Add((uid, arrivedUtc ?? DateTime.UtcNow, raw.ToArray()));
            return uid;
        }
    }

    /// <summary>As after a server was moved: the same messages under other numbers.</summary>
    public void Renumber()
    {
        lock (_lock)
        {
            UidValidity++;
            foreach (var folder in _folders.Values)
            {
                for (var i = 0; i < folder.Count; i++)
                {
                    folder[i] = folder[i] with { Uid = (uint)(i + 1) };
                }
            }
        }
    }

    /// <summary>Asserts that only reading commands were used, each folder was opened read-only, and "seen" was never set.</summary>
    public void AssertOnlyRead()
    {
        Assert.NotEmpty(Commands);
        Assert.All(Commands, c => Assert.Matches(@"^(CAPABILITY|NAMESPACE|ID|NOOP|LOGOUT|LIST|XLIST|EXAMINE|UID SEARCH|UID FETCH)\b", c));
        Assert.All(Commands.Where(c => c.StartsWith("UID FETCH", StringComparison.Ordinal)), c => Assert.DoesNotMatch(@"BODY\[|RFC822(?!\.SIZE)", c));
    }

    [GeneratedRegex(@"^(?:UID )?(?:EXAMINE|SELECT) ""?([^""]+?)""?(?: \(.*\))?$", RegexOptions.IgnoreCase)]
    private static partial Regex Open();

    [GeneratedRegex(@"(\d+):\*")]
    private static partial Regex From();

    [GeneratedRegex(@"SINCE (\S+)", RegexOptions.IgnoreCase)]
    private static partial Regex Since();

    [GeneratedRegex(@"^UID FETCH (\S+) ", RegexOptions.IgnoreCase)]
    private static partial Regex Fetched();

    [GeneratedRegex(@"BODY\.PEEK\[([^\]]*)\](?:<(\d+)\.(\d+)>)?")]
    private static partial Regex Peek();

    /// <summary>The untagged part of the answer; null when the command is not one of these.</summary>
    internal byte[]? Answer(string command, ref string folder)
    {
        lock (_lock)
        {
            if (Open().Match(command) is { Success: true } open)
            {
                folder = open.Groups[1].Value;
                var here = _folders[folder];
                return Bytes($"* FLAGS (\\Seen)\r\n* {here.Count} EXISTS\r\n* 0 RECENT\r\n* OK [UIDVALIDITY {UidValidity}] ok\r\n* OK [UIDNEXT {here.Select(m => m.Uid).DefaultIfEmpty(0u).Max() + 1}] ok\r\n");
            }

            if (command.StartsWith("UID SEARCH", StringComparison.OrdinalIgnoreCase))
            {
                var from = From().Match(command) is { Success: true } f ? uint.Parse(f.Groups[1].Value, CultureInfo.InvariantCulture) : 1;
                var since = Since().Match(command) is { Success: true } s ? DateTime.ParseExact(s.Groups[1].Value.Trim('"'), "d-MMM-yyyy", CultureInfo.InvariantCulture) : DateTime.MinValue;
                var last = _folders[folder].Select(m => m.Uid).DefaultIfEmpty(0u).Max();

                // "101:*" means "101 or the last one", as real servers do.
                var found = _folders[folder].Where(m => (m.Uid >= from || m.Uid == last) && m.ArrivedUtc.Date >= since).Select(m => m.Uid);
                return Bytes($"* SEARCH {string.Join(' ', found)}".TrimEnd() + "\r\n");
            }

            if (Fetched().Match(command) is { Success: true } fetch)
            {
                using var answer = new MemoryStream();
                var here = _folders[folder];
                for (var i = 0; i < here.Count; i++)
                {
                    if (IsIn(fetch.Groups[1].Value, here[i].Uid))
                    {
                        Fetch(answer, command, i + 1, here[i]);
                    }
                }

                return answer.ToArray();
            }

            return null;
        }
    }

    private static void Fetch(Stream answer, string command, int number, (uint Uid, DateTime ArrivedUtc, byte[] Raw) mail)
    {
        var message = MimeMessage.Load(new MemoryStream(mail.Raw));
        answer.Write(Bytes($"* {number} FETCH (UID {mail.Uid}"));
        if (command.Contains("INTERNALDATE", StringComparison.Ordinal))
        {
            answer.Write(Bytes($" INTERNALDATE \"{mail.ArrivedUtc.ToString("dd-MMM-yyyy HH:mm:ss", CultureInfo.InvariantCulture)} +0000\""));
        }

        if (command.Contains("BODYSTRUCTURE", StringComparison.Ordinal))
        {
            answer.Write(Bytes($" BODYSTRUCTURE {Structure(message.Body!)}"));
        }

        if (Peek().Match(command) is { Success: true } peek)
        {
            var section = peek.Groups[1].Value;
            var content = section.StartsWith("HEADER.FIELDS", StringComparison.Ordinal) ? Headers(mail.Raw, section[(section.IndexOf('(') + 1)..^1].Split(' '))
                : section.EndsWith(".HEADER", StringComparison.Ordinal) ? Headers(Raw(((MessagePart)Part(message.Body!, section[..^7])).Message!), null)
                : Content(Part(message.Body!, section));
            if (peek.Groups[2].Success)
            {
                content = [.. content.Skip(int.Parse(peek.Groups[2].Value, CultureInfo.InvariantCulture)).Take(int.Parse(peek.Groups[3].Value, CultureInfo.InvariantCulture))];
            }

            answer.Write(Bytes($" BODY[{section}]{(peek.Groups[2].Success ? $"<{peek.Groups[2].Value}>" : string.Empty)} {{{content.Length}}}\r\n"));
            answer.Write(content);
        }

        answer.Write(Bytes(")\r\n"));
    }

    private static bool IsIn(string set, uint uid) => set.Split(',').Any(part =>
    {
        var ends = part.Split(':');
        return uid >= uint.Parse(ends[0], CultureInfo.InvariantCulture) && (ends[^1] == "*" || uid <= uint.Parse(ends[^1], CultureInfo.InvariantCulture));
    });

    private static MimeEntity Part(MimeEntity root, string path)
    {
        foreach (var step in path.Split('.').Select(int.Parse))
        {
            root = root is Multipart many ? many[step - 1] : root;
        }

        return root;
    }

    private static byte[] Content(MimeEntity part)
    {
        using var raw = new MemoryStream();
        ((MimePart)part).Content!.WriteTo(raw);
        return raw.ToArray();
    }

    private static byte[] Raw(MimeMessage message)
    {
        using var raw = new MemoryStream();
        message.WriteTo(raw);
        return raw.ToArray();
    }

    private static byte[] Headers(byte[] raw, string[]? only)
    {
        var text = Encoding.Latin1.GetString(raw).ReplaceLineEndings("\r\n");
        var kept = new StringBuilder();
        var keep = false;
        foreach (var line in text[..text.IndexOf("\r\n\r\n", StringComparison.Ordinal)].Split("\r\n"))
        {
            keep = line.StartsWith(' ') || line.StartsWith('\t') ? keep : only is null || only.Contains(line.Split(':')[0], StringComparer.OrdinalIgnoreCase);
            kept.Append(keep ? line + "\r\n" : string.Empty);
        }

        return Bytes(kept + "\r\n");
    }

    private static string Structure(MimeEntity part)
    {
        var type = part.ContentType;
        var parameters = type.Parameters.Count == 0 ? "NIL" : $"({string.Join(' ', type.Parameters.Select(p => $"{Quote(p.Name)} {Quote(p.Value)}"))})";
        var disposition = part.ContentDisposition is { } d
            ? $"({Quote(d.Disposition)} {(d.FileName is { } name ? $"(\"filename\" {Quote(name)})" : "NIL")})"
            : "NIL";
        var start = $"({Quote(type.MediaType)} {Quote(type.MediaSubtype)} {parameters} NIL NIL";
        return part switch
        {
            Multipart many => $"({string.Concat(many.Select(Structure))} {Quote(type.MediaSubtype)} {parameters} NIL NIL)",
            MessagePart inner => $"{start} \"7BIT\" 100 (NIL NIL NIL NIL NIL NIL NIL NIL NIL NIL) {Structure(inner.Message!.Body!)} 5 NIL {disposition} NIL NIL)",
            MimePart one => $"{start} {Quote(EncodingOf(one))} {Content(one).Length}{(type.IsMimeType("text", "*") ? " 5" : string.Empty)} NIL {disposition} NIL NIL)",
            _ => throw new NotSupportedException(),
        };
    }

    private static string EncodingOf(MimePart part) => part.Headers[HeaderId.ContentTransferEncoding] ?? "7BIT";

    private static string Quote(string text) => $"\"{text.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"";

    private static byte[] Bytes(string text) => Encoding.Latin1.GetBytes(text);
}

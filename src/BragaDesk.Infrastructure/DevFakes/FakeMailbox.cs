using System.Text.RegularExpressions;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Email;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Mail;
using MimeKit;

namespace BragaDesk.Infrastructure.DevFakes;

/// <summary>
/// What a made-up mailbox receives. The text of a sent message says what comes back at the next check: "[mail reply: Thanks!]",
/// "[mail other: Hi]" (from another address), "[mail automatic: I'm away]", "[mail bounce]". "[mail elsewhere]" is the user's own
/// answer to that reply from another program, one check later.
/// </summary>
internal sealed partial class FakeMailbox
{
    private readonly Lock _lock = new();
    private readonly List<(MailFolderKind Folder, long Uid, int FromCheck, DateTime ArrivedUtc, MimeMessage Message)> _messages = [];
    private int _checks;

    [GeneratedRegex(@"\[mail (reply|other|automatic|elsewhere|bounce)(?:: ([^\]]*))?\]")]
    private static partial Regex Wanted();

    public void Sent(OutgoingEmail email)
    {
        lock (_lock)
        {
            MimeMessage? last = null;
            foreach (Match wanted in Wanted().Matches(email.Text))
            {
                var words = wanted.Groups[2].Value;
                var kind = wanted.Groups[1].Value;
                switch (kind)
                {
                    case "bounce":
                        Add(MailFolderKind.Inbox, 1, Bounce(email));
                        break;
                    case "elsewhere" when last is not null:
                        Add(MailFolderKind.Sent, 2, Answer(last.MessageId!, email.FromName, email.FromAddress, email.ToAddress, email.Subject, "Answered from my phone.", string.Empty));
                        break;
                    default:
                        var address = kind == "other" ? "other-" + email.ToAddress : email.ToAddress;
                        last = Answer(email.MessageId, kind == "other" ? "Jordan Other" : email.ToName, address, email.FromAddress, email.Subject, words, email.Text);
                        if (kind == "automatic")
                        {
                            last.Headers.Add("Auto-Submitted", "auto-replied");
                        }

                        Add(MailFolderKind.Inbox, 1, last);
                        break;
                }
            }
        }
    }

    public IMailReader Open()
    {
        lock (_lock)
        {
            _checks++;
            return new Reader(_messages.Where(m => m.FromCheck <= _checks).ToList());
        }
    }

    private void Add(MailFolderKind folder, int checksFromNow, MimeMessage message) =>
        _messages.Add((folder, _messages.Count + 1, _checks + checksFromNow, DateTime.UtcNow, message));

    private static MimeMessage Answer(string answers, string fromName, string from, string to, string subject, string words, string quoted)
    {
        var message = new MimeMessage { MessageId = $"{Guid.NewGuid():N}@fake.example", InReplyTo = answers, Subject = subject.StartsWith("Re:", StringComparison.Ordinal) ? subject : "Re: " + subject };
        message.From.Add(new MailboxAddress(fromName, from));
        message.To.Add(new MailboxAddress(string.Empty, to));
        message.References.Add(answers);
        var body = new BodyBuilder
        {
            TextBody = words + "\n\nOn Mon, Dec 21, 2026 at 9:00 AM Sender <" + to + "> wrote:\n\n" + string.Join('\n', quoted.ReplaceLineEndings("\n").Split('\n').Select(l => "> " + l)),
        };
        if (words.Contains("attached", StringComparison.OrdinalIgnoreCase))
        {
            body.Attachments.Add("floor-plan.pdf", new byte[] { 1, 2, 3 });
        }

        message.Body = body.ToMessageBody();
        return message;
    }

    private static MimeMessage Bounce(OutgoingEmail email)
    {
        var original = new MimeMessage { MessageId = email.MessageId };
        var status = new MessageDeliveryStatus();
        status.StatusGroups.Add(new HeaderList { { "Reporting-MTA", "dns; mail.fake.example" } });
        status.StatusGroups.Add(new HeaderList { { "Final-Recipient", "rfc822; " + email.ToAddress }, { "Action", "failed" }, { "Status", "5.1.1" } });
        var report = new MultipartReport("delivery-status") { new TextPart("plain") { Text = "The address was not found." }, status, new MessagePart { Message = original } };
        var message = new MimeMessage { MessageId = $"{Guid.NewGuid():N}@fake.example", Subject = "Delivery Status Notification (Failure)", Body = report };
        message.From.Add(new MailboxAddress("Mail Delivery Subsystem", "mailer-daemon@fake.example"));
        message.To.Add(new MailboxAddress(string.Empty, email.FromAddress));
        return message;
    }

    private sealed class Reader(List<(MailFolderKind Folder, long Uid, int FromCheck, DateTime ArrivedUtc, MimeMessage Message)> messages) : IMailReader
    {
        private MailFolderKind _folder;

        public Task<MailFolderState?> OpenAsync(MailFolderKind folder, CancellationToken cancellationToken)
        {
            _folder = folder;

            // The highest number that can be seen: a message for a later check may already have a higher one.
            return Task.FromResult<MailFolderState?>(new(1, Here.Select(m => m.Uid).DefaultIfEmpty(0).Max()));
        }

        public Task<IReadOnlyList<long>> FindAsync(long afterUid, DateTime? sinceUtc, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<long>>([.. Here.Where(m => m.Uid > afterUid && (sinceUtc is null || m.ArrivedUtc >= sinceUtc)).Select(m => m.Uid).Order()]);

        public Task<IReadOnlyList<FoundMail>> ReadHeadersAsync(IReadOnlyList<long> uids, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FoundMail>>([.. Here.Where(m => uids.Contains(m.Uid)).Select(m => new FoundMail(m.Uid, m.ArrivedUtc, MailContent.Read(m.Message).Headers))]);

        public Task<MailText> ReadTextAsync(long uid, CancellationToken cancellationToken) => Task.FromResult(MailContent.Read(One(uid)).Text);

        public Task<DeliveryReport?> ReadReportAsync(long uid, CancellationToken cancellationToken) => Task.FromResult(MailContent.Read(One(uid)).Report);

        private IEnumerable<(MailFolderKind Folder, long Uid, int FromCheck, DateTime ArrivedUtc, MimeMessage Message)> Here => messages.Where(m => m.Folder == _folder);

        private MimeMessage One(long uid) => Here.First(m => m.Uid == uid).Message;
    }
}

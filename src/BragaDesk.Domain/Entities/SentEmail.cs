using BragaDesk.Domain.Common;
using BragaDesk.Domain.Email;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Messages;

namespace BragaDesk.Domain.Entities;

/// <summary>
/// One email the app was asked to send. Saved BEFORE anything is sent, so whatever happens afterwards there is a record.
/// <see cref="Key"/> comes from the browser and is unique per user: the same one never sends twice.
/// </summary>
public sealed class SentEmail : BaseEntity, IAccountOwned
{
    public const int SubjectMaxLength = 300;
    public const int BodyMaxLength = 10_000;
    public const int FooterMaxLength = 1_000;
    public const int MessageIdMaxLength = 320;
    public const string FollowUpTitlePrefix = "Follow up with ";

    private SentEmail()
    {
        FromName = FromAddress = ToName = ToAddress = Subject = Body = MessageId = string.Empty;
    }

    public Guid AccountId { get; private set; }

    public Guid UserId { get; private set; }

    public Guid Key { get; private set; }

    public EmailKind Kind { get; private set; }

    public EmailStatus Status { get; private set; }

    public string FromName { get; private set; }

    public string FromAddress { get; private set; }

    public string ToName { get; private set; }

    public string ToAddress { get; private set; }

    public string Subject { get; private set; }

    /// <summary>What the user wrote.</summary>
    public string Body { get; private set; }

    /// <summary>The postal address and the opt-out sentence; null when they were left out.</summary>
    public string? Footer { get; private set; }

    /// <summary>Ours, without the angle brackets. Replies name it, which is how they will be matched.</summary>
    public string MessageId { get; private set; }

    public Guid? CompanyId { get; private set; }

    public Guid? PersonId { get; private set; }

    /// <summary>Null: no reminder was asked for.</summary>
    public DateOnly? FollowUpOn { get; private set; }

    public DateTime StartedUtc { get; private set; }

    /// <summary>
    /// The server took it. Set at once and on its own, before the activity is recorded: with this and still
    /// <see cref="EmailStatus.Sending"/>, only the recording is missing.
    /// </summary>
    public DateTime? AcceptedUtc { get; private set; }

    public MailProblem? Problem { get; private set; }

    /// <summary>The server's reply number (550), never its text.</summary>
    public int? ReplyCode { get; private set; }

    public SentCopy? Copy { get; private set; }

    public Guid? ActivityId { get; private set; }

    /// <summary>The message of theirs that it answers.</summary>
    public Guid? AnswersId { get; private set; }

    /// <summary>The id the mail server gave it instead of ours, seen in the Sent folder. Replies then name this one.</summary>
    public string? ServerMessageId { get; private set; }

    /// <summary>It came back for good: it reached nobody.</summary>
    public DateTime? BouncedUtc { get; private set; }

    /// <summary>The whole text, as it is sent.</summary>
    public string Text => EmailFooter.Append(Body, Footer);

    public static SentEmail Create(
        Mailbox from,
        Guid key,
        EmailKind kind,
        string toName,
        string toAddress,
        string subject,
        string body,
        string? footer,
        Guid? companyId,
        Guid? personId,
        DateOnly? followUpOn,
        DateTime utcNow,
        Guid? answersId = null)
    {
        ArgumentNullException.ThrowIfNull(from);
        if (kind == EmailKind.Message && companyId is null && personId is null)
        {
            throw new DomainException("A message needs a company or a person.");
        }

        var name = Guard.Text(toName, nameof(ToName), FieldLengths.Name);
        var line = Guard.Text(subject, nameof(Subject), SubjectMaxLength);
        if (HeaderText.HasBreak(name) || HeaderText.HasBreak(line) || HeaderText.HasBreak(from.FromName)
            || !HeaderText.IsAddress(toAddress) || !HeaderText.IsAddress(from.EmailAddress))
        {
            throw new DomainException("A name, an address or the subject can't be used in an email.");
        }

        var email = new SentEmail
        {
            AccountId = from.AccountId,
            UserId = from.UserId,
            Key = Guard.NotEmpty(key, nameof(Key)),
            Kind = Guard.Defined(kind, nameof(Kind)),
            Status = EmailStatus.Sending,
            FromName = from.FromName,
            FromAddress = from.EmailAddress,
            ToName = name,
            ToAddress = toAddress,
            Subject = line,
            Body = Guard.Text(body, nameof(Body), BodyMaxLength).ReplaceLineEndings("\n"),
            Footer = Guard.OptionalText(footer, nameof(Footer), FooterMaxLength),
            CompanyId = Guard.OptionalId(companyId, nameof(CompanyId)),
            PersonId = Guard.OptionalId(personId, nameof(PersonId)),
            FollowUpOn = followUpOn,
            AnswersId = Guard.OptionalId(answersId, nameof(AnswersId)),
            StartedUtc = Guard.Utc(utcNow, nameof(StartedUtc)),
        };
        email.MessageId = $"{email.Id:N}@{HeaderText.DomainOf(from.EmailAddress)}";
        return email;
    }

    /// <summary>Whether a request with the same key asks for this very message, and not for another one.</summary>
    public bool IsSameMessage(string toAddress, string subject, string body) =>
        string.Equals(ToAddress, toAddress.Trim(), StringComparison.OrdinalIgnoreCase)
        && Subject == subject.Trim() && Body == body.Trim().ReplaceLineEndings("\n");

    public void Accept(DateTime utcNow)
    {
        if (Status is EmailStatus.Sending or EmailStatus.Unknown)
        {
            AcceptedUtc = Guard.Utc(utcNow, nameof(utcNow));
        }
    }

    public void Fail(MailProblem problem, int? replyCode)
    {
        if (AcceptedUtc is null && Status is EmailStatus.Sending or EmailStatus.Unknown)
        {
            (Status, Problem, ReplyCode) = (EmailStatus.Failed, Guard.Defined(problem, nameof(Problem)), replyCode);
        }
    }

    /// <summary>Nobody knows whether it went out.</summary>
    public void Lose()
    {
        if (AcceptedUtc is null && Status == EmailStatus.Sending)
        {
            Status = EmailStatus.Unknown;
        }
    }

    /// <summary>
    /// It was sent: the logged activity and the follow-up task, to be saved together with this. Both null when it was recorded
    /// before, and for a test email.
    /// </summary>
    public (Activity? Activity, TaskItem? FollowUp) Record(string contactName, bool mayFollowUp)
    {
        if (Status is EmailStatus.Sent or EmailStatus.Failed)
        {
            return (null, null);
        }

        AcceptedUtc ??= StartedUtc;
        Status = EmailStatus.Sent;
        if (Kind == EmailKind.Test)
        {
            return (null, null);
        }

        // The subject of an answer is theirs: it is shown from here, and never becomes part of what the AI reads.
        var activity = Entities.Activity.Create(
            AccountId, ActivityType.Email, ActivityDirection.Outbound, AcceptedUtc.Value,
            AnswersId is null ? $"Sent an email: {Subject}" : "Answered by email", CompanyId, PersonId, byUserId: UserId);
        ActivityId = activity.Id;
        if (BouncedUtc is not null)
        {
            activity.MarkAsNoContact();
        }

        var task = FollowUpOn is { } dueOn && mayFollowUp
            ? TaskItem.Create(AccountId, FollowUpTitle(contactName), dueOn, CompanyId, PersonId, isFollowUp: true, byUserId: UserId)
            : null;
        return (activity, task);
    }

    public void Bounce(DateTime utcNow) => BouncedUtc ??= Guard.Utc(utcNow, nameof(utcNow));

    public void KnownAs(string messageId)
    {
        if (messageId != MessageId && messageId.Length <= MessageIdMaxLength)
        {
            ServerMessageId ??= messageId;
        }
    }

    public void SetCopy(SentCopy copy) => Copy = Guard.Defined(copy, nameof(Copy));

    public static string FollowUpTitle(string? contactName)
    {
        var title = FollowUpTitlePrefix + contactName;
        return title.Length <= TaskItem.TitleMaxLength ? title : title[..TaskItem.TitleMaxLength].TrimEnd();
    }
}

using BragaDesk.Domain.Common;
using BragaDesk.Domain.Enums;
using BragaDesk.Domain.Messages;

namespace BragaDesk.Domain.Entities;

/// <summary>A message the user writes once and reuses. Its placeholders are filled in by <see cref="MessageText"/>.</summary>
public sealed class MessageTemplate : SoftDeletableEntity, IAccountOwned
{
    public const int NameMaxLength = FieldLengths.ShortText;
    public const int SubjectMaxLength = FieldLengths.Title;
    public const int BodyMaxLength = FieldLengths.LongText;

    private MessageTemplate()
    {
        Name = string.Empty;
        Body = string.Empty;
    }

    public Guid AccountId { get; private set; }

    public string Name { get; private set; }

    public MessageChannel Channel { get; private set; }

    /// <summary>Email only; a LinkedIn message has none.</summary>
    public string? Subject { get; private set; }

    public string Body { get; private set; }

    /// <summary>"Use exactly as written": the AI never rewrites it.</summary>
    public bool UseAsWritten { get; private set; }

    /// <summary>When the user first saved it. Null for a starter template nobody has looked at yet.</summary>
    public DateTime? CheckedUtc { get; private set; }

    public static MessageTemplate Create(Guid accountId, string name, MessageChannel channel, string? subject, string body, bool useAsWritten = false)
    {
        var template = new MessageTemplate { AccountId = Guard.NotEmpty(accountId, nameof(AccountId)) };
        template.Update(name, channel, subject, body);
        template.UseAsWritten = useAsWritten;
        return template;
    }

    public void SetUseAsWritten(bool useAsWritten) => UseAsWritten = useAsWritten;

    /// <summary>The user read it and pressed Save. Only the first time counts.</summary>
    public void MarkChecked(DateTime utcNow) => CheckedUtc ??= utcNow;

    public void Update(string name, MessageChannel channel, string? subject, string body)
    {
        Guard.Defined(channel, nameof(Channel));
        var values = (
            Name: Guard.Text(name, nameof(Name), NameMaxLength),
            Subject: channel == MessageChannel.Email ? Guard.Text(subject, nameof(Subject), SubjectMaxLength) : null,
            Body: Guard.Text(body, nameof(Body), BodyMaxLength));

        if ((MessageText.Problem(values.Subject) ?? MessageText.Problem(values.Body)) is { } problem)
        {
            throw new DomainException(problem);
        }

        Channel = channel;
        (Name, Subject, Body) = values;
    }
}

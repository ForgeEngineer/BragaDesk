namespace BragaDesk.Application.Common.Messaging;

/// <summary>Exists only in the public demo. Anywhere else <c>DemoGuardBehavior</c> answers 404, as if there were no such address.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class OnlyInDemoAttribute : Attribute;

/// <summary>Never happens in the public demo: 409 <c>not_in_demo</c> with <paramref name="why"/>. Nothing changes anywhere else.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class NotInDemoAttribute(string why) : Attribute
{
    /// <summary>For everything about a mailbox.</summary>
    public const string NoMailbox = "This is a demo, so no mailbox can be connected. Never type the password of your email here. Sending is only pretend.";

    public string Why { get; } = why;
}

namespace BragaDesk.Application.Common.Messaging;

/// <summary>
/// Put on a command or query that only a manager (role Owner) may send. <c>ManagerGuardBehavior</c> answers 403
/// <c>owner_only</c> to anybody else. <paramref name="what"/> completes "Only a manager can …".
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true, AllowMultiple = false)]
public sealed class ManagerOnlyAttribute(string what) : Attribute
{
    public string What { get; } = what;
}

namespace BragaDesk.Application.Common.Messaging;

/// <summary>
/// Marks a command that changes data. <c>ReadOnlyGuardBehavior</c> blocks it while the account is read-only.
/// Every <c>*Command</c> implements this or <see cref="IAllowedWhenReadOnly"/> (enforced by architecture tests).
/// </summary>
public interface IMutatingCommand;

namespace BragaDesk.Application.Common.Messaging;

/// <summary>Marks a command that must still work while the account is read-only (e.g. sign out).</summary>
public interface IAllowedWhenReadOnly;

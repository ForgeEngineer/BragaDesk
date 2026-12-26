namespace BragaDesk.Domain.Common;

/// <summary>Thrown when a domain guard is violated. Callers validate input first, so this signals a bug.</summary>
public sealed class DomainException(string message) : Exception(message);

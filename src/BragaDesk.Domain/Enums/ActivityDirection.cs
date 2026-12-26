namespace BragaDesk.Domain.Enums;

/// <summary>
/// Who reached whom. The follow-up rules count Outbound attempts since the last Inbound reply.
/// Stored and sent as an integer; values start at 1.
/// </summary>
public enum ActivityDirection
{
    /// <summary>We contacted them.</summary>
    Outbound = 1,

    /// <summary>They contacted us or replied.</summary>
    Inbound = 2,

    /// <summary>Our own notes; not a contact.</summary>
    Internal = 3,
}

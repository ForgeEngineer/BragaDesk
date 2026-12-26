namespace BragaDesk.Domain.Enums;

/// <summary>How a company or person came to us. Stored and sent as an integer; values start at 1.</summary>
public enum Source
{
    Website = 1,
    Referral = 2,
    LinkedIn = 3,
    Ad = 4,
    WalkIn = 5,
    Import = 6,
    Other = 7,
}

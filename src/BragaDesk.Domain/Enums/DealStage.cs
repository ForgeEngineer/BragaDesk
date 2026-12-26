namespace BragaDesk.Domain.Enums;

/// <summary>The one default pipeline. Won and Lost are closed stages. Stored and sent as an integer; values start at 1.</summary>
public enum DealStage
{
    New = 1,
    Contacted = 2,
    Meeting = 3,
    ProposalSent = 4,
    Won = 5,
    Lost = 6,
}

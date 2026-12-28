using BragaDesk.Application.Features.Import;
using BragaDesk.Domain.Common;

namespace BragaDesk.Application.Common;

/// <summary>The limits that are smaller in the public demo. Everything else is the same number everywhere.</summary>
/// <param name="People">Active people on a team, open invites included.</param>
/// <param name="ImportRows">Data rows of one file.</param>
public sealed record AccountLimits(int People, int ImportRows)
{
    public static AccountLimits Normal { get; } = new(TeamLimits.MaxPeople, ImportLimits.MaxRows);

    public static AccountLimits Demo { get; } = new(DemoLimits.People, DemoLimits.ImportRows);
}

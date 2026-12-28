using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.Infrastructure.Persistence.Configurations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Identity;

/// <summary>
/// For tools/reset-password.ps1 only: whoever has the settings of the server helps a user whom no manager can help. No endpoint
/// leads here. The database keeps only the hash of the token, like for every link.
/// </summary>
public static class ServerResetLinks
{
    /// <summary>The token of a new link for the active user with this email; null when there is none. An older link stops working.</summary>
    public static async Task<string?> CreateAsync(AppDbContext db, string email, DateTime utcNow, CancellationToken ct)
    {
        var wanted = new UpperInvariantLookupNormalizer().NormalizeEmail(email.Trim());
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        if (await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.NormalizedEmail == wanted && u.DeactivatedUtc == null, ct) is not { } user)
        {
            return null;
        }

        // Nobody is signed in here, so the tenant filter is lifted, and the user's own account named instead.
        await db.WaitForTeamAsync(user.AccountId, ct);
        var link = await db.TeamLinks.IgnoreQueryFilters([QueryFilterNames.Tenant]).FirstOrDefaultAsync(
            l => l.AccountId == user.AccountId && l.UserId == user.Id && l.Kind == TeamLinkKind.ServerReset && l.UsedUtc == null && l.CancelledUtc == null, ct);
        var token = RefreshTokenHasher.Generate();
        if (link is null)
        {
            var isManager = await db.UserRoles.AnyAsync(r => r.UserId == user.Id && r.RoleId == RoleConfiguration.OwnerRoleId, ct);
            db.TeamLinks.Add(TeamLink.ServerReset(
                user.AccountId, user.Id, user.Email!, isManager ? UserRoles.Owner : UserRoles.Member, RefreshTokenHasher.Hash(token), utcNow));
        }
        else
        {
            link.Renew(user.Id, RefreshTokenHasher.Hash(token), utcNow);
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return token;
    }
}

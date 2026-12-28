using BragaDesk.Application.Interfaces;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Identity;

public sealed class UserAccessReader(AppDbContext db, IClock clock) : IUserAccess
{
    public Task<UserAccess?> FindAsync(Guid userId, CancellationToken cancellationToken)
    {
        // An account of the demo is over at its minute, whether or not it was deleted yet.
        var now = clock.UtcNow;
        return db.Users.AsNoTracking()
            .Where(u => u.Id == userId && u.DeactivatedUtc == null && !db.Accounts.Any(a => a.Id == u.AccountId && a.EndsUtc <= now))
            .Select(u => new UserAccess(u.AccountId, db.UserRoles.Any(r => r.UserId == u.Id && r.RoleId == RoleConfiguration.OwnerRoleId)))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<bool> IsOverAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        return db.Users.AnyAsync(u => u.Id == userId && db.Accounts.Any(a => a.Id == u.AccountId && a.EndsUtc <= now), cancellationToken);
    }
}

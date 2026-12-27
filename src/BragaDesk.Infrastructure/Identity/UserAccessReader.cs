using BragaDesk.Application.Interfaces;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Identity;

public sealed class UserAccessReader(AppDbContext db) : IUserAccess
{
    public Task<UserAccess?> FindAsync(Guid userId, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking()
            .Where(u => u.Id == userId && u.DeactivatedUtc == null)
            .Select(u => new UserAccess(u.AccountId, db.UserRoles.Any(r => r.UserId == u.Id && r.RoleId == RoleConfiguration.OwnerRoleId)))
            .FirstOrDefaultAsync(cancellationToken);
}

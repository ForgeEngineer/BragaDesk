using System.Linq.Expressions;
using BragaDesk.Application.Common;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Team;
using BragaDesk.Application.Features.Demo;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.Infrastructure.Persistence.Configurations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Identity;

/// <summary>Users are outside the tenant filter, so everything here names the account of the token itself.</summary>
public sealed class TeamAdmin(
    AppDbContext db, ITenantContext tenant, IUserAccess access, IRefreshTokenService refreshTokens, ILookupNormalizer normalizer, IClock clock, AccountLimits limits) : ITeamAdmin
{
    private static readonly Error OnlyManagers = Error.Forbidden(ErrorCodes.OwnerOnly, "Only a manager can change the team.");
    private static readonly Error InviteNotFound = Error.NotFound(message: "This invite was not found. It may have been used or cancelled already.");

    private readonly Error _full = Error.LimitReached(
        ErrorCodes.TeamFull, $"A team has at most {limits.People} people, open invites included. Cancel an invite or remove somebody first.");

    private static readonly Error LastManager = Error.Conflict(
        ErrorCodes.LastManager, "The team needs at least one manager. Make somebody else a manager first.");

    private Guid Account => tenant.AccountId ?? Guid.Empty;

    private IQueryable<AppUser> People => db.Users.Where(u => u.AccountId == Account);

    private IQueryable<AppUser> Active => People.Where(u => u.DeactivatedUtc == null);

    private IQueryable<TeamLink> Pending(TeamLinkKind kind) =>
        db.TeamLinks.Where(l => l.Kind == kind && l.UsedUtc == null && l.CancelledUtc == null);

    public async Task<TeamPageDto> GetAsync(bool everything, CancellationToken cancellationToken)
    {
        var people = await People.AsNoTracking()
            .OrderBy(u => u.Name).ThenBy(u => u.Id)
            .Select(u => new
            {
                u.Id, u.Name, u.Email, IsActive = u.DeactivatedUtc == null,
                Role = db.UserRoles.Any(r => r.UserId == u.Id && r.RoleId == RoleConfiguration.OwnerRoleId) ? UserRoles.Owner : UserRoles.Member,
            })
            .ToListAsync(cancellationToken);
        if (!everything)
        {
            return new TeamPageDto(
                people.Where(p => p.IsActive).Select(p => new TeamPersonDto(p.Id, p.Name, p.Role)).ToList(), null, null, limits.People);
        }

        var companies = await db.Companies.Where(c => c.InChargeUserId != null).GroupBy(c => c.InChargeUserId!.Value)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        var alone = await db.People.Where(p => p.InChargeUserId != null && p.CompanyId == null).GroupBy(p => p.InChargeUserId!.Value)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        var tasks = await db.Tasks.Where(t => t.AssignedToUserId != null && t.CompletedUtc == null).GroupBy(t => t.AssignedToUserId!.Value)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        var now = clock.UtcNow;
        var links = await db.TeamLinks.AsNoTracking().Where(l => l.UsedUtc == null && l.CancelledUtc == null)
            .OrderByDescending(l => l.CreatedUtc).ThenBy(l => l.Id).ToListAsync(cancellationToken);
        var names = people.ToDictionary(p => p.Id, p => p.Name);

        return new TeamPageDto(
            people.Where(p => p.IsActive).Select(p => new TeamPersonDto(
                p.Id, p.Name, p.Role, p.Email, companies.GetValueOrDefault(p.Id) + alone.GetValueOrDefault(p.Id), tasks.GetValueOrDefault(p.Id),
                links.FirstOrDefault(l => l.Kind == TeamLinkKind.PasswordReset && l.UserId == p.Id && l.Works(now))?.ExpiresUtc)).ToList(),
            links.Where(l => l.Kind == TeamLinkKind.Invite).Select(l => ToDto(l, names.GetValueOrDefault(l.CreatedByUserId), now)).ToList(),
            people.Where(p => !p.IsActive).Select(p => new TeamPersonDto(p.Id, p.Name, p.Role, p.Email)).ToList(),
            limits.People);
    }

    public Task<Result<InviteLinkDto>> InviteAsync(string email, string role, CancellationToken cancellationToken) =>
        ChangeAsync<InviteLinkDto>(async (me, now) =>
        {
            var wanted = normalizer.NormalizeEmail(email);
            if (await People.Where(u => u.NormalizedEmail == wanted).Select(u => new { u.Name, IsActive = u.DeactivatedUtc == null })
                .FirstOrDefaultAsync(cancellationToken) is { } known)
            {
                // Their own team only. That an email belongs to somebody elsewhere is never said here.
                return Error.Conflict(ErrorCodes.AlreadyOnTeam, known.IsActive
                    ? $"{known.Name} is on the team already."
                    : $"{known.Name} was on the team before. Bring them back instead: they are under “People who left”.");
            }

            var invite = (await Pending(TeamLinkKind.Invite).ToListAsync(cancellationToken)).FirstOrDefault(l => normalizer.NormalizeEmail(l.Email) == wanted);
            if (invite is not null && invite.Works(now))
            {
                return Error.Conflict(ErrorCodes.AlreadyInvited, "There is an open invite for this email already. Make a new link there, or cancel it first.");
            }

            if (await IsFullAsync(now, cancellationToken))
            {
                return _full;
            }

            var token = RefreshTokenHasher.Generate();
            if (invite is null)
            {
                invite = TeamLink.Invite(Account, email, role, me, RefreshTokenHasher.Hash(token), now);
                db.TeamLinks.Add(invite);
            }
            else
            {
                invite.ChangeRole(role); // an expired one for the same person: used again
                invite.Renew(me, RefreshTokenHasher.Hash(token), now);
            }

            return new InviteLinkDto(ToDto(invite, await NameAsync(me, cancellationToken), now), token);
        }, cancellationToken);

    public Task<Result<InviteLinkDto>> RenewInviteAsync(Guid inviteId, CancellationToken cancellationToken) =>
        ChangeAsync<InviteLinkDto>(async (me, now) =>
        {
            if (await Pending(TeamLinkKind.Invite).FirstOrDefaultAsync(l => l.Id == inviteId, cancellationToken) is not { } invite)
            {
                return InviteNotFound;
            }

            if (!invite.Works(now) && await IsFullAsync(now, cancellationToken))
            {
                return _full;
            }

            var token = RefreshTokenHasher.Generate();
            invite.Renew(me, RefreshTokenHasher.Hash(token), now);
            return new InviteLinkDto(ToDto(invite, await NameAsync(me, cancellationToken), now), token);
        }, cancellationToken);

    public Task<Result<bool>> CancelInviteAsync(Guid inviteId, CancellationToken cancellationToken) =>
        ChangeAsync<bool>(async (_, now) =>
        {
            if (await Pending(TeamLinkKind.Invite).FirstOrDefaultAsync(l => l.Id == inviteId, cancellationToken) is not { } invite)
            {
                return InviteNotFound;
            }

            invite.Cancel(now);
            return true;
        }, cancellationToken);

    public Task<Result<bool>> ChangeRoleAsync(Guid userId, string role, CancellationToken cancellationToken) =>
        ChangeAsync<bool>(async (_, now) =>
        {
            if (!await Active.AnyAsync(u => u.Id == userId, cancellationToken))
            {
                return CrmErrors.UserNotFound;
            }

            var toManager = role == UserRoles.Owner;
            if (toManager == (await access.FindAsync(userId, cancellationToken))!.IsManager)
            {
                return true;
            }

            if (!toManager && !await HasOtherManagerAsync(userId, cancellationToken))
            {
                return LastManager;
            }

            await db.UserRoles.Where(r => r.UserId == userId).ExecuteDeleteAsync(cancellationToken);
            db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = userId, RoleId = toManager ? RoleConfiguration.OwnerRoleId : RoleConfiguration.MemberRoleId });

            // Links a former manager made, or one to a password that nobody may reset now.
            await CancelLinksAsync(l => l.CreatedByUserId == userId || (l.Kind != TeamLinkKind.Invite && l.UserId == userId), now, cancellationToken);
            return true;
        }, cancellationToken);

    public Task<Result<bool>> RemoveAsync(Guid userId, Guid? giveToUserId, CancellationToken cancellationToken) =>
        ChangeAsync<bool>(async (me, now) =>
        {
            if (userId == me)
            {
                return Error.Conflict(ErrorCodes.NotYourself, "You can't remove yourself. Another manager can do it.");
            }

            if (!await Active.AnyAsync(u => u.Id == userId, cancellationToken)
                || (giveToUserId is { } to && (to == userId || !await Active.AnyAsync(u => u.Id == to, cancellationToken))))
            {
                return CrmErrors.UserNotFound;
            }

            if (!await HasOtherManagerAsync(userId, cancellationToken))
            {
                return LastManager;
            }

            await SetDeactivatedAsync(userId, now, cancellationToken);
            await refreshTokens.RevokeAllAsync(userId, cancellationToken);
            await DisconnectMailboxAsync(userId, cancellationToken);

            // As plain updates of the one column: "last changed" stays, because nothing about the customer changed.
            await db.Companies.Where(c => c.InChargeUserId == userId)
                .ExecuteUpdateAsync(set => set.SetProperty(c => c.InChargeUserId, giveToUserId), cancellationToken);
            await db.People.Where(p => p.InChargeUserId == userId)
                .ExecuteUpdateAsync(set => set.SetProperty(p => p.InChargeUserId, giveToUserId), cancellationToken);
            await db.Tasks.Where(t => t.AssignedToUserId == userId && t.CompletedUtc == null)
                .ExecuteUpdateAsync(set => set.SetProperty(t => t.AssignedToUserId, giveToUserId), cancellationToken);

            // What they put off was off their own list only.
            await db.Snoozes.Where(s => s.UserId == userId).ExecuteDeleteAsync(cancellationToken);

            // A link they made and kept must not bring them back in.
            await CancelLinksAsync(l => l.CreatedByUserId == userId || l.UserId == userId, now, cancellationToken);
            return true;
        }, cancellationToken);

    public Task<Result<bool>> BringBackAsync(Guid userId, CancellationToken cancellationToken) =>
        ChangeAsync<bool>(async (_, now) =>
        {
            if (!await People.AnyAsync(u => u.Id == userId && u.DeactivatedUtc != null, cancellationToken))
            {
                return CrmErrors.UserNotFound;
            }

            if (await IsFullAsync(now, cancellationToken))
            {
                return _full;
            }

            // Again, for a sign-in or a mailbox that was being saved in the very moment they were removed.
            await refreshTokens.RevokeAllAsync(userId, cancellationToken);
            await DisconnectMailboxAsync(userId, cancellationToken);
            await SetDeactivatedAsync(userId, null, cancellationToken);
            return true;
        }, cancellationToken);

    public Task<Result<ResetLinkDto>> CreateResetLinkAsync(Guid userId, CancellationToken cancellationToken) =>
        ChangeAsync<ResetLinkDto>(async (me, now) =>
        {
            if (await Active.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, cancellationToken) is not { } user)
            {
                return CrmErrors.UserNotFound;
            }

            if ((await access.FindAsync(userId, cancellationToken))!.IsManager)
            {
                return Error.Conflict(ErrorCodes.MembersOnly, userId == me
                    ? "Change your own password under Settings, Profile."
                    : "A manager's password can't be reset by another manager.");
            }

            // The invented people of the demo. A link would let the visitor sign in as them.
            if (user.PasswordHash is null)
            {
                return Error.Conflict(DemoErrors.NotInDemoCode, $"{user.Name} is made up for this demo, so nobody signs in as them.");
            }

            var token = RefreshTokenHasher.Generate();
            var hash = RefreshTokenHasher.Hash(token);
            var link = await Pending(TeamLinkKind.PasswordReset).FirstOrDefaultAsync(l => l.UserId == userId, cancellationToken);
            if (link is null)
            {
                link = TeamLink.PasswordReset(Account, userId, user.Email!, me, hash, now);
                db.TeamLinks.Add(link);
            }
            else
            {
                link.Renew(me, hash, now);
            }

            return new ResetLinkDto(user.Name, user.Email!, link.ExpiresUtc, token);
        }, cancellationToken);

    public Task<Result<bool>> CancelResetLinkAsync(Guid userId, CancellationToken cancellationToken) =>
        ChangeAsync<bool>(async (_, now) =>
        {
            if (!await Active.AnyAsync(u => u.Id == userId, cancellationToken))
            {
                return CrmErrors.UserNotFound;
            }

            await CancelLinksAsync(l => l.Kind == TeamLinkKind.PasswordReset && l.UserId == userId, now, cancellationToken);
            return true;
        }, cancellationToken);

    /// <summary>One change of the team at a time, by somebody who is a manager at that moment. All of it is saved, or nothing.</summary>
    private async Task<Result<T>> ChangeAsync<T>(Func<Guid, DateTime, Task<Result<T>>> work, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.WaitForTeamAsync(Account, ct);
        if (tenant.UserId is not { } me || !await access.IsManagerAsync(tenant, ct))
        {
            return OnlyManagers;
        }

        var result = await work(me, clock.UtcNow);
        if (result.IsSuccess)
        {
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        return result;
    }

    private async Task<bool> IsFullAsync(DateTime now, CancellationToken ct) =>
        await Active.CountAsync(ct) + await Pending(TeamLinkKind.Invite).CountAsync(l => l.ExpiresUtc > now, ct) >= limits.People;

    private Task<bool> HasOtherManagerAsync(Guid userId, CancellationToken ct) =>
        Active.AnyAsync(u => u.Id != userId && db.UserRoles.Any(r => r.UserId == u.Id && r.RoleId == RoleConfiguration.OwnerRoleId), ct);

    // The stamp changes too: UserManager writes the whole row, and one it read before this must not put the old value back.
    private Task SetDeactivatedAsync(Guid userId, DateTime? utc, CancellationToken ct)
    {
        var stamp = Guid.NewGuid().ToString();
        return People.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(set => set.SetProperty(u => u.DeactivatedUtc, utc).SetProperty(u => u.ConcurrencyStamp, stamp), ct);
    }

    private Task DisconnectMailboxAsync(Guid userId, CancellationToken ct) =>
        db.Mailboxes.Where(m => m.UserId == userId).ExecuteUpdateAsync(set => set.SetProperty(m => m.ProtectedPassword, (string?)null), ct);

    private Task CancelLinksAsync(Expression<Func<TeamLink, bool>> which, DateTime now, CancellationToken ct) =>
        db.TeamLinks.Where(l => l.UsedUtc == null && l.CancelledUtc == null).Where(which)
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.CancelledUtc, now).SetProperty(l => l.UpdatedUtc, now), ct);

    private Task<string?> NameAsync(Guid userId, CancellationToken ct) => People.Where(u => u.Id == userId).Select(u => u.Name).FirstOrDefaultAsync(ct);

    private static InviteDto ToDto(TeamLink link, string? invitedBy, DateTime now) =>
        new(link.Id, link.Email, link.Role, invitedBy, link.ExpiresUtc, !link.Works(now));
}

internal static class TeamTurn
{
    /// <summary>Until the transaction ends, nobody else changes who is on this team, joins it or uses one of its links.</summary>
    public static Task WaitForTeamAsync(this AppDbContext db, Guid accountId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({"team:" + accountId}, 0))", ct);
}

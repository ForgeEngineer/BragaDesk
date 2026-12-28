using System.Security.Cryptography;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Auth;
using BragaDesk.Application.Features.Auth.Commands.Register;
using BragaDesk.Application.Features.Demo;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Infrastructure.Identity;
using BragaDesk.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BragaDesk.Infrastructure.Demo;

/// <summary>Without the demo. The commands are refused before they get here.</summary>
public sealed class NoDemoAccounts : IDemoAccounts
{
    public Task<Result<AuthUser>> LookAroundAsync(string timeZoneId, CancellationToken cancellationToken) => Task.FromResult<Result<AuthUser>>(Error.NotFound());

    public Task<Result<AuthUser>> CreateAsync(RegisterCommand user, bool withSampleData, string timeZoneId, CancellationToken cancellationToken) =>
        Task.FromResult<Result<AuthUser>>(Error.NotFound());
}

/// <summary>Makes demo accounts, each in one transaction: all of it, or nothing.</summary>
public sealed class DemoAccounts(
    AppDbContext db, UserManager<AppUser> users, IdentityService identity, IStarterTemplates templates, IDemoCleanupSignal cleanup, DemoMode mode, IClock clock)
    : IDemoAccounts
{
    private const string Letters = "abcdefghjkmnpqrstuvwxyz23456789";
    private const string Me = "me";

    public Task<Result<AuthUser>> LookAroundAsync(string timeZoneId, CancellationToken cancellationToken) =>
        InTurnAsync(async now =>
        {
            var story = DemoStoryFile.Story;
            var account = NewAccount(story.Account.Name, timeZoneId, now.AddHours(DemoLimits.LookAroundHours), withSampleData: true);
            db.Accounts.Add(account);
            await db.SaveChangesAsync(cancellationToken);

            var code = Code();
            var sam = await AddUserAsync(account, story.User, code, UserRoles.Owner, now);
            await WriteStoryAsync(account, sam, code, now, cancellationToken);
            return new AuthUser(sam.Id, sam.Email!, sam.Name, account.Id, UserRoles.Owner) { HasPassword = false };
        }, cancellationToken);

    public Task<Result<AuthUser>> CreateAsync(RegisterCommand user, bool withSampleData, string timeZoneId, CancellationToken cancellationToken) =>
        InTurnAsync(async now =>
        {
            var account = NewAccount(user.AccountName, timeZoneId, now.AddDays(DemoLimits.AccountDays), withSampleData);
            var registered = await identity.RegisterInAsync(account, user.Email, user.Password, user.Name, cancellationToken);
            if (registered.IsFailure)
            {
                return registered;
            }

            var manager = await users.Users.FirstAsync(u => u.Id == registered.Value.Id, cancellationToken);
            if (withSampleData)
            {
                await WriteStoryAsync(account, manager, Code(), now, cancellationToken);
            }
            else
            {
                db.Mailboxes.Add(DemoUserSetup.MailboxOf(manager));
                await db.SaveChangesAsync(cancellationToken);
            }

            return registered;
        }, cancellationToken);

    /// <summary>One new account at a time, so there are never more than allowed.</summary>
    private async Task<Result<AuthUser>> InTurnAsync(Func<DateTime, Task<Result<AuthUser>>> make, CancellationToken ct)
    {
        if (!mode.IsOn)
        {
            return Error.NotFound();
        }

        cleanup.Wake();
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtextextended('demo:new', 0))", ct);
        var now = clock.UtcNow;
        if (await db.Accounts.CountAsync(a => a.EndsUtc > now, ct) >= mode.MaxAccounts)
        {
            return DemoErrors.Full;
        }

        var made = await make(now);
        if (made.IsSuccess)
        {
            await transaction.CommitAsync(ct);
        }

        return made;
    }

    private static Account NewAccount(string name, string timeZoneId, DateTime endsUtc, bool withSampleData)
    {
        var account = Account.Create(name);
        account.UpdateSettings(timeZoneId, account.FollowUpCadenceDays, account.FollowUpMaxAttempts, account.StaleDealDays);
        account.UpdateAi(true, account.AiDailyCapUsd, account.AiMonthlyCapUsd); // only prepared examples: nothing is sent, nothing costs
        account.MakeDemo(endsUtc, withSampleData);
        if (withSampleData)
        {
            DemoStory.Describe(account);
        }

        return account;
    }

    private async Task WriteStoryAsync(Account account, AppUser manager, string code, DateTime now, CancellationToken ct)
    {
        manager.MarkIntroductionSeen(now); // "Three things to try" takes its place
        var everybody = new Dictionary<string, AppUser> { [Me] = manager };
        foreach (var member in DemoStoryFile.Story.Team)
        {
            everybody[member.Key!] = await AddUserAsync(account, member, code, UserRoles.Member, now);
        }

        new DemoStory(db, templates, now, account, everybody).Write();
        await db.SaveChangesAsync(ct);
    }

    /// <summary>An invented person. Without a password, nobody can sign in as them.</summary>
    private async Task<AppUser> AddUserAsync(Account account, DemoUser from, string code, string role, DateTime now)
    {
        var user = AppUser.Create(account.Id, $"{from.Email}.{code}@{DemoStoryFile.Story.Account.Website}", from.Name, now);
        Check(await users.CreateAsync(user));
        Check(await users.AddToRoleAsync(user, role));
        return user;
    }

    private static void Check(IdentityResult result)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException("Could not add a user of the demo: " + string.Join(", ", result.Errors.Select(e => e.Code)));
        }
    }

    private static string Code() => RandomNumberGenerator.GetString(Letters, 10);
}

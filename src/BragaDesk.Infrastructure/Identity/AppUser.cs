using Microsoft.AspNetCore.Identity;

namespace BragaDesk.Infrastructure.Identity;

/// <summary>
/// A person who signs in. Email is the only identifier: <see cref="IdentityUser{TKey}.UserName"/> is always the email.
/// Lives in Infrastructure because it derives from Identity's user type (Domain stays framework-free).
/// <para>
/// Deliberately NOT <c>IAccountOwned</c>, so the global tenant filter does not apply: sign-in has to find the user
/// by email before any account is known (there is no token yet). Users are looked up through <c>UserManager</c> in
/// <c>IdentityService</c>, and as a team only by <c>TeamStore</c>, which names the account itself.
/// <c>QueryFilterCoverageTests</c> lists this exclusion explicitly.
/// </para>
/// <para>
/// Never deleted: activities, tasks and companies point to it (every foreign key is Restrict), so the history keeps its names.
/// Somebody who leaves is deactivated (<see cref="DeactivatedUtc"/>, set only by <c>TeamAdmin</c>).
/// </para>
/// </summary>
public sealed class AppUser : IdentityUser<Guid>
{
    public const int NameMaxLength = Domain.Common.FieldLengths.Name;

    private AppUser()
    {
        Name = string.Empty;
    }

    /// <summary>Display name.</summary>
    public string Name { get; private set; }

    public Guid AccountId { get; private set; }

    public DateTime CreatedUtc { get; private set; }

    /// <summary>When the user finished or skipped the introduction. Null: it is shown after signing in.</summary>
    public DateTime? IntroductionSeenUtc { get; private set; }

    /// <summary>When "Getting started" on Today was finished or hidden.</summary>
    public DateTime? GettingStartedHiddenUtc { get; private set; }

    /// <summary>What Today shows in a team: "Mine" (false), or "Everybody".</summary>
    public bool TodayShowsEverybody { get; private set; }

    /// <summary>When they were removed from the team. Null: active. A removed user can't sign in, and every request of theirs is refused.</summary>
    public DateTime? DeactivatedUtc { get; private set; }

    public void MarkIntroductionSeen(DateTime utcNow) => IntroductionSeenUtc ??= utcNow;

    public void HideGettingStarted(DateTime utcNow) => GettingStartedHiddenUtc ??= utcNow;

    public void Rename(string name) => Name = name;

    public static AppUser Create(Guid accountId, string email, string name, DateTime utcNow)
    {
        if (accountId == Guid.Empty)
        {
            throw new ArgumentException("AccountId is required.", nameof(accountId));
        }

        return new AppUser
        {
            Id = Guid.CreateVersion7(),
            AccountId = accountId,
            UserName = email,
            Email = email,
            Name = name,
            CreatedUtc = utcNow,
        };
    }
}

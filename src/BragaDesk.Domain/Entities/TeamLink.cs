using BragaDesk.Domain.Common;
using BragaDesk.Domain.Enums;

namespace BragaDesk.Domain.Entities;

/// <summary>
/// A link a manager made and gives to somebody by hand: an invite, or a way to choose another password. It works once and for
/// a short time. Only the hash of its token is here, so nobody who reads the database can use it. Which account, which email
/// and which role are decided here, never by whoever opens it. A record of what was handed out, so no soft delete.
/// </summary>
public sealed class TeamLink : BaseEntity, IAccountOwned
{
    /// <summary>Hex SHA-256.</summary>
    public const int TokenHashLength = 64;

    private TeamLink()
    {
        Email = Role = TokenHash = string.Empty;
    }

    public Guid AccountId { get; private set; }

    public TeamLinkKind Kind { get; private set; }

    /// <summary>Who it is for. It can't be changed by whoever opens the link.</summary>
    public string Email { get; private set; }

    /// <summary>What an invited person will be (<see cref="UserRoles"/>).</summary>
    public string Role { get; private set; }

    /// <summary>The user it is about: whose password, or who joined with it. Null for an invite nobody used.</summary>
    public Guid? UserId { get; private set; }

    /// <summary>The manager who made it, or who made it again last.</summary>
    public Guid CreatedByUserId { get; private set; }

    public string TokenHash { get; private set; }

    public DateTime ExpiresUtc { get; private set; }

    public DateTime? UsedUtc { get; private set; }

    public DateTime? CancelledUtc { get; private set; }

    /// <summary>Neither used nor cancelled. It may have expired: then a new link can be made for it.</summary>
    public bool IsPending => UsedUtc is null && CancelledUtc is null;

    public static TeamLink Invite(Guid accountId, string email, string role, Guid byUserId, string tokenHash, DateTime utcNow)
    {
        var link = new TeamLink
        {
            AccountId = Guard.NotEmpty(accountId, nameof(AccountId)),
            Kind = TeamLinkKind.Invite,
            Email = Guard.Text(email, nameof(Email), FieldLengths.Email),
            Role = KnownRole(role),
        };
        link.Renew(byUserId, tokenHash, utcNow);
        return link;
    }

    public static TeamLink PasswordReset(Guid accountId, Guid userId, string email, Guid byUserId, string tokenHash, DateTime utcNow)
    {
        var link = new TeamLink
        {
            AccountId = Guard.NotEmpty(accountId, nameof(AccountId)),
            Kind = TeamLinkKind.PasswordReset,
            Email = Guard.Text(email, nameof(Email), FieldLengths.Email),
            Role = UserRoles.Member,
            UserId = Guard.NotEmpty(userId, nameof(UserId)),
        };
        link.Renew(byUserId, tokenHash, utcNow);
        return link;
    }

    /// <summary>Made outside the app, by whoever runs the server. Nobody of the team made it, so it carries the user's own id.</summary>
    public static TeamLink ServerReset(Guid accountId, Guid userId, string email, string role, string tokenHash, DateTime utcNow)
    {
        var link = new TeamLink
        {
            AccountId = Guard.NotEmpty(accountId, nameof(AccountId)),
            Kind = TeamLinkKind.ServerReset,
            Email = Guard.Text(email, nameof(Email), FieldLengths.Email),
            Role = KnownRole(role),
            UserId = Guard.NotEmpty(userId, nameof(UserId)),
        };
        link.Renew(userId, tokenHash, utcNow);
        return link;
    }

    /// <summary>Another token and the whole time again. The old link stops working, because its hash is gone.</summary>
    public void Renew(Guid byUserId, string tokenHash, DateTime utcNow)
    {
        MustBePending();
        if (tokenHash.Length != TokenHashLength)
        {
            throw new DomainException("A link keeps the hash of its token, not the token.");
        }

        var now = Guard.Utc(utcNow, nameof(utcNow));
        CreatedByUserId = Guard.NotEmpty(byUserId, nameof(CreatedByUserId));
        TokenHash = tokenHash;
        ExpiresUtc = Kind switch
        {
            TeamLinkKind.Invite => now.AddDays(TeamLimits.InviteDays),
            TeamLinkKind.ServerReset => now.AddHours(TeamLimits.ServerResetHours),
            _ => now.AddHours(TeamLimits.ResetHours),
        };
    }

    /// <summary>Inviting the same person again may give them another role.</summary>
    public void ChangeRole(string role)
    {
        MustBePending();
        Role = KnownRole(role);
    }

    public bool Works(DateTime utcNow) => IsPending && utcNow < ExpiresUtc;

    public void Use(Guid userId, DateTime utcNow)
    {
        if (!Works(utcNow))
        {
            throw new DomainException("This link doesn't work any more.");
        }

        UserId = Guard.NotEmpty(userId, nameof(UserId));
        UsedUtc = Guard.Utc(utcNow, nameof(utcNow));
    }

    public void Cancel(DateTime utcNow)
    {
        if (IsPending)
        {
            CancelledUtc = Guard.Utc(utcNow, nameof(utcNow));
        }
    }

    private void MustBePending()
    {
        if (!IsPending)
        {
            throw new DomainException("This link was used or cancelled.");
        }
    }

    private static string KnownRole(string role) =>
        UserRoles.All.Contains(role) ? role : throw new DomainException($"Unknown role '{role}'.");
}

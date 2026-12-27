using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;

namespace BragaDesk.UnitTests.Domain;

public sealed class TeamLinkTests
{
    private static readonly DateTime Now = new(2027, 3, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly string Hash = new('a', TeamLink.TokenHashLength);
    private static readonly Guid Account = Guid.NewGuid();
    private static readonly Guid Manager = Guid.NewGuid();

    private static TeamLink Invite() => TeamLink.Invite(Account, "ana@x.example", UserRoles.Member, Manager, Hash, Now);

    [Fact]
    public void An_invite_works_for_7_days_and_a_new_password_for_24_hours()
    {
        var (invite, reset) = (Invite(), TeamLink.PasswordReset(Account, Guid.NewGuid(), "ana@x.example", Manager, Hash, Now));
        Assert.True(invite.Works(Now.AddDays(7).AddTicks(-1)));
        Assert.False(invite.Works(Now.AddDays(7)));
        Assert.True(reset.Works(Now.AddHours(24).AddTicks(-1)));
        Assert.False(reset.Works(Now.AddHours(24)));
    }

    [Fact]
    public void It_works_once()
    {
        var link = Invite();
        link.Use(Guid.NewGuid(), Now);
        Assert.False(link.Works(Now));
        Assert.Throws<DomainException>(() => link.Use(Guid.NewGuid(), Now));
        Assert.Throws<DomainException>(() => link.Renew(Manager, Hash, Now));
        link.Cancel(Now);
        Assert.Null(link.CancelledUtc); // it was used, and that stays so
    }

    [Fact]
    public void Cancelled_or_too_old_it_can_not_be_used()
    {
        var link = Invite();
        Assert.Throws<DomainException>(() => link.Use(Guid.NewGuid(), Now.AddDays(8)));
        link.Cancel(Now);
        Assert.Throws<DomainException>(() => link.Use(Guid.NewGuid(), Now));
        Assert.Throws<DomainException>(() => link.Renew(Manager, Hash, Now));
        Assert.Throws<DomainException>(() => link.ChangeRole(UserRoles.Owner));
    }

    [Fact]
    public void A_new_link_replaces_the_old_one_and_has_the_whole_time_again()
    {
        var link = Invite();
        var other = new string('b', TeamLink.TokenHashLength);
        link.Renew(Manager, other, Now.AddDays(9));
        Assert.Equal((other, Now.AddDays(16)), (link.TokenHash, link.ExpiresUtc));
        Assert.True(link.Works(Now.AddDays(10)));
    }

    [Fact]
    public void It_never_keeps_the_token_itself_nor_an_unknown_role()
    {
        Assert.Throws<DomainException>(() => TeamLink.Invite(Account, "ana@x.example", UserRoles.Member, Manager, "the-token-itself", Now));
        Assert.Throws<DomainException>(() => TeamLink.Invite(Account, "ana@x.example", "Boss", Manager, Hash, Now));
    }
}

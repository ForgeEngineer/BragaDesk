using BragaDesk.Infrastructure.Persistence;
using Npgsql;

namespace BragaDesk.UnitTests;

/// <summary>On a server: few connections and an encrypted one, unless the string says otherwise. On your own computer: as it is.</summary>
public sealed class DatabaseConnectionTests
{
    private const string Secret = "zq7";
    private const string Remote = "Host=db.x.example;Port=6543;Database=d;Username=u;Password=none";

    private static NpgsqlConnectionStringBuilder Server(string text, int? max = null) => new(DatabaseConnection.Prepare(text, max, isServer: true));

    [Fact]
    public void Your_own_computer_uses_it_unchanged() =>
        Assert.Equal(Remote, DatabaseConnection.Prepare(Remote, null, isServer: false));

    [Fact]
    public void A_server_gets_few_connections_and_encryption()
    {
        var used = Server(Remote);

        Assert.Equal((10, SslMode.Require, GssEncryptionMode.Disable), (used.MaxPoolSize, used.SslMode, used.GssEncryptionMode));
        Assert.Equal(("db.x.example", 6543, "d", "u", "none"), (used.Host, used.Port, used.Database, used.Username, used.Password));
    }

    [Fact]
    public void What_the_string_says_stays_and_the_setting_wins_over_it()
    {
        var used = Server(Remote + ";SSL Mode=VerifyFull;Maximum Pool Size=4;Minimum Pool Size=2");
        Assert.Equal((4, SslMode.VerifyFull), (used.MaxPoolSize, used.SslMode));

        used = Server(Remote + ";Maximum Pool Size=40;Minimum Pool Size=9", max: 3);
        Assert.Equal((3, 3), (used.MaxPoolSize, used.MinPoolSize));
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public void A_database_on_the_same_computer_needs_no_encryption(string host)
    {
        var text = $"Host={host};Database=d;Username=u;Password=none";

        Assert.Equal(SslMode.Prefer, Server(text).SslMode);
        Assert.False(DatabaseConnection.MayBeUnencrypted(text));
    }

    [Theory]
    [InlineData("Disable", true)]
    [InlineData("Prefer", true)]
    [InlineData("Require", false)]
    public void Going_without_encryption_over_a_network_is_noticed(string mode, bool noticed) =>
        Assert.Equal(noticed, DatabaseConnection.MayBeUnencrypted($"{Remote};SSL Mode={mode}"));

    [Theory]
    [InlineData($"Database=d;Username=u;Password={Secret}", "names no server")]
    [InlineData($"Host=h;Username=u;Password={Secret}", "names no database")]
    [InlineData($"Host=h;Database=d;Password={Secret}", "names no user")]
    [InlineData("Host=h;Database=d;Username=zq7", "has no password")]
    [InlineData("postgres://zq7:zq7@h/d", "can't be read")]
    [InlineData("Host=h;Port=zq7", "can't be read")]
    public void A_wrong_one_is_named_without_quoting_it(string text, string says)
    {
        var problem = DatabaseConnection.Problem(text);

        Assert.Contains(says, problem);
        Assert.DoesNotContain("zq7", problem);
    }

    [Fact]
    public void A_good_one_has_no_problem() => Assert.Null(DatabaseConnection.Problem(Remote));
}

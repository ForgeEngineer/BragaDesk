using System.Net;
using BragaDesk.Infrastructure.Demo;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.IntegrationTests.Auth;
using BragaDesk.IntegrationTests.Persistence;
using BragaDesk.IntegrationTests.Postgres;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Hosting;

/// <summary>
/// What the app does with its database when it starts, as on a server: it creates it, updates it, or refuses and changes nothing.
/// Every test has databases of its own. Updating old ones is in <see cref="DatabaseUpdateTests"/>.
/// </summary>
[Collection("One at a time: much work for the computer")]
public sealed class DatabaseAtStartTests : DatabaseStartLab
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_missing_or_an_empty_database_becomes_a_complete_one_and_the_app_works(bool exists, bool isDemo)
    {
        var database = Keep(exists ? TestDatabase.CreateEmpty() : TestDatabase.NameSeparate());

        using (var server = On(database, isDemo))
        {
            Assert.Equal(HttpStatusCode.OK, (await server.Https().GetAsync("/api/v1/auth/registration")).StatusCode);
            Assert.Equal(!exists, server.Log().Contains("It was created."));
            Assert.False(File.Exists(Path.Combine(server.Logs, "start-problem.txt")));
            if (!isDemo)
            {
                await AuthHttp.RegisterNewAsync(server.Https());
            }
        }

        Assert.Equal(await ExpectedShapeAsync(), await DatabaseCopy.ShapeOfAsync(database));

        // Up to date: the next start has nothing to do, and does nothing.
        var before = await DatabaseCopy.OfAsync(database);
        Assert.Equal(isDemo, before.Contains("DemoMarks: ("));
        using var again = On(database, isDemo);
        Assert.Equal(HttpStatusCode.OK, (await again.Https().GetAsync("/api/v1/auth/registration")).StatusCode);
        Assert.DoesNotContain(Updating, again.Log());
        Assert.Equal(before, await DatabaseCopy.OfAsync(database));
    }

    [Theory]
    [InlineData(BeforeDemo, true)] // old tables, with accounts
    [InlineData(BeforeTeams, true)]
    [InlineData(null, true)] // up to date, with accounts
    [InlineData(null, false)] // marked by the demo, and one step is missing
    public async Task The_demo_and_real_data_never_mix_and_nothing_at_all_is_changed(string? version, bool isDemo)
    {
        var database = await OldAsync(version);
        if (!isDemo)
        {
            await DatabaseCopy.RunAsync(database, $"INSERT INTO \"DemoMarks\" VALUES (1, now()); DELETE FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" = '{BeforeTeams}'");
        }

        var before = await DatabaseCopy.OfAsync(database);

        using var server = On(database, isDemo);
        var refused = Assert.Throws<InvalidOperationException>(() => server.Https());

        Assert.Equal(before, await DatabaseCopy.OfAsync(database));
        Assert.Contains(isDemo ? DemoDatabase.HasRealAccounts : DemoDatabase.BelongsToDemo, refused.Message);
        Assert.Contains(isDemo ? "this database has accounts" : "belongs to the public demo", server.StartProblem());
        Assert.DoesNotContain(Updating, server.Log()); // it was not even tried
    }

    [Theory]
    [InlineData("CREATE TABLE orders (id int); INSERT INTO orders VALUES (7)")]
    [InlineData("CREATE VIEW orders AS SELECT 1 AS one")]
    [InlineData("CREATE SCHEMA shop; CREATE TABLE shop.orders (id int)")]
    [InlineData("CREATE SCHEMA shop; CREATE TABLE shop.\"__EFMigrationsHistory\" (\"MigrationId\" text, \"ProductVersion\" text)")]
    [InlineData("CREATE TABLE \"__EFMigrationsHistory\" (\"MigrationId\" varchar(150) PRIMARY KEY, \"ProductVersion\" varchar(32) NOT NULL); INSERT INTO \"__EFMigrationsHistory\" VALUES ('20250101000000_Shop', '9.0.0')")]
    public async Task A_database_of_another_program_is_refused_and_not_changed(string sql)
    {
        var database = Keep(TestDatabase.CreateEmpty());
        await DatabaseCopy.RunAsync(database, sql);
        var before = await DatabaseCopy.OfAsync(database);

        foreach (var isDemo in new[] { false, true })
        {
            using var server = On(database, isDemo);
            Assert.Contains(DatabasePreparation.AnotherProgram, Assert.Throws<InvalidOperationException>(() => server.Https()).Message);
            Assert.Contains("holds tables of another program", server.StartProblem());
            Assert.Equal(before, await DatabaseCopy.OfAsync(database));
        }
    }

    [Fact]
    public async Task What_an_extension_or_the_provider_put_there_is_no_other_program()
    {
        var provider = TestDatabase.CreatePlainUser();
        Users.Add(provider);
        var database = Keep(TestDatabase.CreateEmpty());
        await DatabaseCopy.RunAsync(database, $"CREATE EXTENSION pg_stat_statements; CREATE SCHEMA auth AUTHORIZATION \"{provider}\"; CREATE TABLE auth.users (id int); ALTER TABLE auth.users OWNER TO \"{provider}\"");

        using var server = On(database);
        Assert.Equal(HttpStatusCode.OK, (await server.Https().GetAsync("/api/v1/auth/registration")).StatusCode);
    }

    [Fact]
    public async Task A_user_who_may_not_create_databases_is_told_to_make_an_empty_one_and_then_it_works()
    {
        var user = TestDatabase.CreatePlainUser();
        Users.Add(user);
        var (name, asAdmin) = TestDatabase.NameSeparate();
        Databases.Add(name);
        string As(string connectionString) => new NpgsqlConnectionStringBuilder(connectionString) { Username = user, Password = "test" }.ConnectionString;

        using (var server = On(As(asAdmin)))
        {
            Assert.Contains("Create an empty database with this name, and start again", Assert.Throws<InvalidOperationException>(() => server.Https()).Message);
            Assert.Contains("Create an empty database with this name, and start again", server.StartProblem());
            AssertNothingPrivate(As(asAdmin), server.StartProblem() + server.Log());
        }

        Assert.False(TestDatabase.Exists(name));

        // An empty one that belongs to somebody else: this user may open it, and make nothing in it.
        var others = Keep(TestDatabase.CreateEmpty());
        using (var server = On(As(others)))
        {
            Assert.Contains(DatabasePreparation.CannotMakeTables, Assert.Throws<InvalidOperationException>(() => server.Https()).Message);
            AssertNothingPrivate(As(others), server.StartProblem() + server.Log());
        }

        Assert.Empty(await DatabaseCopy.ColumnsAsync(others));

        // Its own, as a hosting page makes it.
        using var works = On(As(Keep(TestDatabase.CreateEmpty(owner: user))));
        Assert.Equal(HttpStatusCode.OK, (await works.Https().GetAsync("/api/v1/auth/registration")).StatusCode);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)] // may not create databases: the question helps more than "create an empty one"
    public async Task A_name_that_differs_only_in_capital_letters_makes_no_second_database_but_a_question(bool isDemo, bool isPlainUser)
    {
        var (name, wanted) = TestDatabase.NameSeparate();
        Databases.Add(name); // only there when this test fails
        var existing = TestDatabase.InCapitals(name);
        Assert.NotEqual(name, existing);
        var database = Keep(TestDatabase.CreateEmpty(named: existing));
        if (isPlainUser)
        {
            var user = TestDatabase.CreatePlainUser();
            Users.Add(user);
            wanted = new NpgsqlConnectionStringBuilder(wanted) { Username = user, Password = "test" }.ConnectionString;
        }

        using (var server = On(wanted, isDemo))
        {
            var question = $"There is already a database called \"{existing}\". Did you mean that one?";
            Assert.Contains(question, Assert.Throws<InvalidOperationException>(() => server.Https()).Message);
            Assert.Contains(question, server.StartProblem());
            AssertNothingPrivate(wanted, server.StartProblem() + server.Log()); // not the name that was typed, nor the user's password
        }

        Assert.False(TestDatabase.Exists(name));
        Assert.Empty(await DatabaseCopy.ColumnsAsync(database));

        // Written exactly like that, it works.
        if (!isPlainUser)
        {
            using var works = On(database, isDemo);
            Assert.Equal(HttpStatusCode.OK, (await works.Https().GetAsync("/api/v1/auth/registration")).StatusCode);
        }
    }

    [Fact]
    public async Task Who_may_not_see_the_names_of_the_databases_is_not_asked_and_goes_on()
    {
        var user = TestDatabase.CreatePlainUser();
        Users.Add(user);
        var database = Keep(TestDatabase.CreateEmpty());
        var existing = new NpgsqlConnectionStringBuilder(database).Database!;
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(database) { Username = user, Password = "test" }.ConnectionString);
        await connection.OpenAsync();
        Assert.Equal(existing, await DatabasePreparation.FindSimilarAsync(connection, TestDatabase.InCapitals(existing), default));

        // Counts in this one throwaway database only.
        await DatabaseCopy.RunAsync(database, "REVOKE SELECT ON pg_catalog.pg_database FROM PUBLIC");
        Assert.Null(await DatabasePreparation.FindSimilarAsync(connection, TestDatabase.InCapitals(existing), default));
        await using var goesOn = new NpgsqlCommand("SELECT 1", connection);
        Assert.Equal(1, await goesOn.ExecuteScalarAsync());
    }

    [Fact]
    public async Task A_newer_database_is_never_changed()
    {
        const string future = "INSERT INTO \"__EFMigrationsHistory\" VALUES ('20990101000000_Future', '99.0.0')";

        // Only newer: it works, and the log says so.
        var newer = await OldAsync(null);
        await DatabaseCopy.RunAsync(newer, future);
        var before = await DatabaseCopy.OfAsync(newer);
        using (var server = On(newer))
        {
            Assert.Equal(HttpStatusCode.OK, (await server.Https().GetAsync("/api/v1/auth/registration")).StatusCode);
            Assert.Contains("newer than this version of the app", server.Log());
        }

        Assert.Equal(before, await DatabaseCopy.OfAsync(newer));

        // Newer, and without a step this version needs: it waits, as before, and touches nothing.
        var mixed = await OldAsync(BeforeDemo);
        await DatabaseCopy.RunAsync(mixed, future);
        before = await DatabaseCopy.OfAsync(mixed);
        using (var server = On(mixed))
        {
            await ProblemAsync(await server.Https().GetAsync("/api/v1/auth/registration"), HttpStatusCode.ServiceUnavailable, "database_outdated");
            Assert.Contains("changes that this version does not know", server.Log());
        }

        Assert.Equal(before, await DatabaseCopy.OfAsync(mixed));
    }

    [Fact]
    public async Task Turned_off_it_creates_nothing()
    {
        var (name, missing) = TestDatabase.NameSeparate();
        Databases.Add(name);
        using (var server = On(missing, settings: ("Database:UpdateAtStart", "false")))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await server.Https().GetAsync("/health")).StatusCode);
        }

        Assert.False(TestDatabase.Exists(name));

        var empty = Keep(TestDatabase.CreateEmpty());
        using (var server = On(empty, settings: ("Database:UpdateAtStart", "false")))
        {
            await ProblemAsync(await server.Https().GetAsync("/api/v1/auth/registration"), HttpStatusCode.ServiceUnavailable, "database_outdated");
        }

        Assert.Empty(await DatabaseCopy.ColumnsAsync(empty));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_database_that_answers_only_after_the_start_gets_the_same_checks_and_the_same_update(bool isOfAnotherProgram)
    {
        var database = Keep(TestDatabase.CreateEmpty());
        if (isOfAnotherProgram)
        {
            await DatabaseCopy.RunAsync(database, "CREATE TABLE orders (id int)");
        }

        TestDatabase.AllowConnections(Databases[^1], false);
        using var server = On(database);
        var client = server.Https();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/health")).StatusCode);

        TestDatabase.AllowConnections(Databases[^1], true);
        await Task.Delay(TimeSpan.FromSeconds(5.5)); // it asks again after 5 seconds
        var answer = await client.GetAsync("/api/v1/auth/registration");
        if (isOfAnotherProgram)
        {
            await ProblemAsync(answer, HttpStatusCode.ServiceUnavailable, "database_wrong_kind");
            Assert.Contains("holds tables of another program", server.StartProblem());
            Assert.Single(await DatabaseCopy.ColumnsAsync(database));
        }
        else
        {
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            Assert.Equal(await ExpectedShapeAsync(), await DatabaseCopy.ShapeOfAsync(database));
        }
    }
}

using System.Data.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.IntegrationTests.Email;
using BragaDesk.IntegrationTests.Postgres;
using BragaDesk.IntegrationTests.Team;
using BragaDesk.Application.Features.People;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;
using Npgsql;

namespace BragaDesk.IntegrationTests.Hosting;

/// <summary>
/// A server stops the app whenever nobody uses it, also in the middle of something. With the real background check, on a database
/// of its own: what was cut off left nothing behind, and the next start does all of it, once.
/// </summary>
public sealed class CutOffTests
{
    [Theory]
    [InlineData(true)] // the app is stopped as a server stops it
    [InlineData(false)] // the connection is gone from one moment to the next, as when the program is killed
    public async Task Replies_cut_off_in_the_middle_are_read_completely_at_the_next_start(bool politely)
    {
        var (name, connectionString) = TestDatabase.CreateSeparate();
        var keys = Path.Combine(Path.GetTempPath(), $"bd-test-keys-{Guid.NewGuid():N}");
        using var lab = new MailLab();
        try
        {
            // Before: an email went out with a reminder, and three answers wait in the mailbox while the app sleeps.
            Guid account;
            var before = NewApp();
            {
                var sam = await TeamWorld.SamAsync(before);
                account = sam.Api.AccountId;
                await TeamWorld.WithMailboxesAsync(lab, sam);
                for (var i = 0; i < 3; i++)
                {
                    var to = await TeamWorld.OdetteAsync(sam.Api);
                    var sent = await TeamWorld.PostEmailAsync(sam.Api, to, extra: new { followUpOn = "2030-01-15" });
                    sent.EnsureSuccessStatusCode();
                    var id = (await sent.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>()).GetProperty("id").GetGuid();
                    lab.Mailbox(TeamWorld.MailUser(sam)).Put(Answer(to, id));
                }
            }

            var start = await StateAsync(connectionString, account);
            Assert.Equal((0, 0, 3), (start.Replies, start.Inbound, start.OpenTasks));

            // It wakes up, reads, has everything ready to be saved, and is cut off right there.
            var middle = new StopsBeforeSaving();
            var cut = NewApp();
            cut.RunsReplyCheck = true;
            cut.Change = services => services.ConfigureDbContext<AppDbContext>(o => o.AddInterceptors(middle));
            _ = cut.CreateClient();
            await middle.Reached.Task.WaitAsync(TimeSpan.FromSeconds(30));
            if (politely)
            {
                await cut.DisposeAsync();
            }
            else
            {
                await KillConnectionsAsync(connectionString);
                middle.GoOn.TrySetResult();
                await cut.DisposeAsync();
            }

            Assert.Equal(start, await StateAsync(connectionString, account));

            // The next start: everything, once. And one more start adds nothing.
            for (var i = 0; i < 2; i++)
            {
                var next = NewApp();
                next.RunsReplyCheck = true;
                var checkedBefore = await LastCheckAsync(connectionString);
                _ = next.CreateClient();
                for (var wait = 0; await LastCheckAsync(connectionString) == checkedBefore; wait++)
                {
                    Assert.True(wait < 150, "The check did not run after the start.");
                    await Task.Delay(200);
                }

                await next.DisposeAsync();
                var end = await StateAsync(connectionString, account);
                Assert.Equal((3, 3, 0), (end.Replies, end.Inbound, end.OpenTasks));
            }

            await before.DisposeAsync();
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            TestDatabase.DropSeparate(name);
            if (Directory.Exists(keys))
            {
                Directory.Delete(keys, recursive: true);
            }
        }

        // The keys outlive each start, as on a server: a factory deletes only a folder of its own.
        BragaDeskApiFactory NewApp() => new() { Mail = lab, Database = connectionString, KeysPath = keys, KeepsKeys = true };
    }

    private static MimeMessage Answer(PersonDto from, Guid sent)
    {
        var message = new MimeMessage { Subject = "Re: Hello", MessageId = $"{Guid.NewGuid():N}@x.example", InReplyTo = $"{sent:N}@rivera.example", Body = new TextPart("plain") { Text = "Call me Tuesday." } };
        message.From.Add(new MailboxAddress(from.Name, from.Email!));
        message.To.Add(new MailboxAddress("Sam", "sam@rivera.example"));
        return message;
    }

    private sealed record State(int Replies, int Inbound, int OpenTasks, long Position);

    private static async Task<State> StateAsync(string connectionString, Guid account)
    {
        await using var db = Open(connectionString);
        return new State(
            await db.ReceivedEmails.IgnoreQueryFilters().CountAsync(r => r.AccountId == account),
            await db.Activities.IgnoreQueryFilters().CountAsync(a => a.AccountId == account && a.Direction == ActivityDirection.Inbound),
            await db.Tasks.IgnoreQueryFilters().CountAsync(t => t.AccountId == account && t.CompletedUtc == null),
            await db.MailPositions.IgnoreQueryFilters().Where(p => p.Folder == MailFolderKind.Inbox).SumAsync(p => p.LastUid));
    }

    private static async Task<DateTime?> LastCheckAsync(string connectionString)
    {
        await using var db = Open(connectionString);
        return await db.Mailboxes.IgnoreQueryFilters().Select(m => m.LastCheckedUtc).SingleAsync();
    }

    private static AppDbContext Open(string connectionString) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options, new Persistence.TestTenant());

    private static async Task KillConnectionsAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        await connection.OpenAsync();
        await using var kill = new NpgsqlCommand("SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = current_database() AND pid <> pg_backend_pid()", connection);
        await kill.ExecuteNonQueryAsync();
    }

    /// <summary>Holds the transaction with the replies in it just before it is final.</summary>
    private sealed class StopsBeforeSaving : DbTransactionInterceptor
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource GoOn { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<ReceivedEmail>().Any())
            {
                Reached.TrySetResult();
                await GoOn.Task.WaitAsync(cancellationToken);
            }

            return result;
        }
    }
}

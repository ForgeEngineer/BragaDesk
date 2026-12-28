using System.Collections.Concurrent;
using System.Diagnostics.Tracing;
using System.Net;
using System.Net.Sockets;
using BragaDesk.API.BackgroundServices;
using BragaDesk.API.Security;
using BragaDesk.Infrastructure.Ai;
using BragaDesk.Infrastructure.Mail;
using BragaDesk.IntegrationTests.Crm;
using BragaDesk.IntegrationTests.Team;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace BragaDesk.IntegrationTests.Demo;

/// <summary>Alone, because it hears every connection of this process, also those of other tests.</summary>
[CollectionDefinition(nameof(HearsEveryConnection), DisableParallelization = true)]
public sealed class HearsEveryConnection;

[Collection(nameof(HearsEveryConnection))]
public sealed class DemoConnectionTests
{
    [Fact]
    public async Task The_demo_connects_to_its_database_and_to_nothing_else()
    {
        using var lab = new DemoLab();
        List<ServiceDescriptor> services = [];
        NpgsqlConnection.ClearAllPools(); // so that the connection to the database is heard as well
        using var ear = new Ear();

        // Everything the real services would need is there, and must be ignored.
        var app = lab.Start(isDemo: true, ("Anthropic:ApiKey", "sk-looks-like-a-real-key"));
        app.RunsEmailRecovery = true;
        app.Change = s => services = [.. s];
        var sam = await Visitor.LookAroundAsync(app);
        await Visitor.RegisterAsync(app, withSampleData: false);
        await using (var db = lab.Open())
        {
            var ana = await db.Users.FirstAsync(u => u.AccountId == sam.Api.AccountId && u.Name == "Ana Torres");
            var (me, her) = (new Member(sam.Api, sam.UserId, "Sam"), new Member(sam.Api, ana.Id, "Ana"));
            var odette = await db.People.IgnoreQueryFilters().FirstAsync(p => p.AccountId == sam.Api.AccountId && p.Name == "Ida Wren");
            var email = new { key = Guid.NewGuid(), companyId = odette.CompanyId, personId = odette.Id, to = odette.Email, subject = "Hi", body = "Hi" };
            Assert.True((await sam.Api.SendAsync(HttpMethod.Post, "/api/v1/emails", email)).IsSuccessStatusCode);
            var template = await db.MessageTemplates.IgnoreQueryFilters().FirstAsync(t => t.AccountId == sam.Api.AccountId);
            Assert.True((await sam.Api.SendAsync(HttpMethod.Post, $"/api/v1/templates/{template.Id}/draft", new { personId = odette.Id })).IsSuccessStatusCode);

            var world = await EveryEndpointTests.WorldAsync(me, her);
            foreach (var (endpoint, rule) in EveryEndpointTests.Rules)
            {
                await EveryEndpointTests.CallAsync(sam.Api.Http, endpoint, rule, world);
            }
        }

        var server = new NpgsqlConnectionStringBuilder(lab.Database);
        Assert.NotEmpty(ear.Connections); // it does hear
        Assert.All(ear.Connections, to => Assert.Equal(server.Port, to.Port));
        Assert.All(ear.Names, name => Assert.Equal(server.Host, name));

        // They are not only unused: the app doesn't have them.
        Type[] never = [typeof(MailKitMailClient), typeof(MailTrust), typeof(MailPasswordVault), typeof(AnthropicModelClient), typeof(AiSetup), typeof(ReplyCheckService)];
        Assert.NotEmpty(services);
        Assert.Empty(services.Where(s => never.Contains(s.ServiceType) || never.Contains(s.IsKeyedService ? null : s.ImplementationType)));
    }

    [Fact]
    public async Task The_ear_hears_a_connection_to_somewhere_else()
    {
        using var ear = new Ear();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var client = new TcpClient();
        await client.ConnectAsync("localhost", port);
        Assert.Contains(ear.Connections, c => c.Port == port);
        Assert.Contains("localhost", ear.Names);
    }

    private sealed class Ear : EventListener
    {
        private readonly ConcurrentQueue<IPEndPoint> _connections = new();
        private readonly ConcurrentQueue<string> _names = new();

        public IReadOnlyCollection<IPEndPoint> Connections => _connections;

        public IReadOnlyCollection<string> Names => _names;

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name is "System.Net.Sockets" or "System.Net.NameResolution")
            {
                EnableEvents(source, EventLevel.Informational);
            }
        }

        protected override void OnEventWritten(EventWrittenEventArgs e)
        {
            if (e is { EventSource.Name: "System.Net.Sockets", EventName: "ConnectStart" })
            {
                // "InterNetwork:16:{21,56,127,0,0,1,…}": the first two numbers are the port.
                var text = e.Payload![0]!.ToString()!;
                var bytes = text[(text.IndexOf('{') + 1)..].TrimEnd('}').Split(',').Select(byte.Parse).ToArray();
                var address = text.StartsWith("InterNetworkV6", StringComparison.Ordinal) ? new IPAddress(bytes[6..22]) : new IPAddress(bytes[2..6]);
                _connections.Enqueue(new IPEndPoint(address, (bytes[0] << 8) + bytes[1]));
            }
            else if (e is { EventSource.Name: "System.Net.NameResolution", EventName: "ResolutionStart" })
            {
                _names.Enqueue(e.Payload![0]!.ToString()!);
            }
        }
    }
}

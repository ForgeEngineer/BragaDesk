using System.Net;
using System.Net.Sockets;
using System.Text;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Mail;
using Microsoft.Extensions.Logging.Abstractions;

namespace BragaDesk.IntegrationTests.Email;

/// <summary>The real mail client with the real rules: where it may connect, and whom it trusts there.</summary>
public sealed class MailServerSafetyTests : IDisposable
{
    private readonly MailLab _lab = new();

    public void Dispose() => _lab.Dispose();

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("10.1.2.3")]
    [InlineData("169.254.169.254")]
    [InlineData("::1")]
    [InlineData("fe80::1")]
    [InlineData("203.0.114.9", "192.168.1.10")] // one public address does not excuse a private one
    public async Task A_name_that_leads_to_a_private_address_is_refused_outside_development(params string[] addresses)
    {
        var client = Client(allowPrivate: false, new MailTrust(), addresses);

        var check = await client.CheckAsync(Server("mail.rivera.example", 465, "imap.rivera.example", 993), CancellationToken.None);

        Assert.Equal((MailProblem.AddressNotAllowed, MailProblem.AddressNotAllowed), (check.Sending.Problem, check.Incoming!.Problem));
    }

    [Theory]
    [InlineData("localhost", 465)]
    [InlineData("127.0.0.1", 465)]
    [InlineData("mail.rivera.example", 25)]
    [InlineData("mail.rivera.example", 5432)]
    public async Task Other_ports_and_names_of_this_computer_are_refused_before_looking_anything_up(string host, int port)
    {
        var client = new MailKitMailClient(
            new MailSafety(false), new MailTrust(), NullLogger<MailKitMailClient>.Instance, (_, _) => throw new InvalidOperationException("looked up"));

        Assert.Equal(MailProblem.AddressNotAllowed, (await client.CheckAsync(Server(host, port), CancellationToken.None)).Sending.Problem);
    }

    [Fact]
    public async Task A_certificate_nobody_trusts_is_refused_and_so_is_one_for_another_name()
    {
        var untrusted = Client(allowPrivate: true, new MailTrust(), "127.0.0.1");
        var check = await untrusted.CheckAsync(Server("localhost", _lab.SmtpPort, "localhost", _lab.ImapPort), CancellationToken.None);
        Assert.Equal((MailProblem.BadCertificate, MailProblem.BadCertificate), (check.Sending.Problem, check.Incoming!.Problem));

        var otherName = Client(allowPrivate: true, new LabTrust(_lab.Root), "127.0.0.1");
        Assert.Equal(MailProblem.BadCertificate, (await otherName.CheckAsync(Server("mail.rivera.example", _lab.SmtpPort), CancellationToken.None)).Sending.Problem);

        // Guard: with the right name and a trusted issuer the same server works.
        Assert.Null((await otherName.CheckAsync(Server("localhost", _lab.SmtpPort), CancellationToken.None)).Sending.Problem);
    }

    [Fact]
    public async Task A_server_without_encryption_never_gets_the_password()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var heard = new StringBuilder();
        var serving = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            using var reader = new StreamReader(client.GetStream(), Encoding.ASCII);
            await client.GetStream().WriteAsync("220 plain\r\n"u8.ToArray());
            while (await reader.ReadLineAsync() is { } line)
            {
                heard.AppendLine(line);
                await client.GetStream().WriteAsync("250-plain\r\n250 AUTH PLAIN LOGIN\r\n"u8.ToArray());
            }
        });

        var client = Client(allowPrivate: true, new MailTrust(), "127.0.0.1");
        var check = await client.CheckAsync(Server("localhost", ((IPEndPoint)listener.LocalEndpoint).Port), CancellationToken.None);

        Assert.Equal(MailProblem.NotEncrypted, check.Sending.Problem);
        await Task.WhenAny(serving, Task.Delay(2000));
        Assert.DoesNotContain("AUTH", heard.ToString());
    }

    [Fact]
    public async Task A_name_that_does_not_exist_and_a_server_that_does_not_answer_are_told_apart()
    {
        var unknown = new MailKitMailClient(
            new MailSafety(true), new MailTrust(), NullLogger<MailKitMailClient>.Instance, (_, _) => throw new SocketException((int)SocketError.HostNotFound));
        Assert.Equal(MailProblem.ServerNotFound, (await unknown.CheckAsync(Server("nowhere.example", 465), CancellationToken.None)).Sending.Problem);

        using var closed = new TcpListener(IPAddress.Loopback, 0);
        closed.Start();
        var port = ((IPEndPoint)closed.LocalEndpoint).Port;
        closed.Stop();
        Assert.Equal(MailProblem.CannotConnect, (await Client(true, new MailTrust(), "127.0.0.1").CheckAsync(Server("localhost", port), CancellationToken.None)).Sending.Problem);
    }

    private static MailKitMailClient Client(bool allowPrivate, MailTrust trust, params string[] addresses) => new(
        new MailSafety(allowPrivate), trust, NullLogger<MailKitMailClient>.Instance, (_, _) => Task.FromResult(addresses.Select(IPAddress.Parse).ToArray()));

    private static MailServer Server(string host, int port, string? imapHost = null, int? imapPort = null) =>
        new(host, port, imapHost, imapPort, "me@rivera.example", MailLab.Password);
}

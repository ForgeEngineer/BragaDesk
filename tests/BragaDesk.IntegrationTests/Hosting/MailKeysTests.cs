using System.Net;
using BragaDesk.Application.Features.Email;
using BragaDesk.IntegrationTests.Email;
using BragaDesk.IntegrationTests.Team;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.DataProtection.XmlEncryption;
using Microsoft.Extensions.DependencyInjection;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Hosting;

/// <summary>A server where Windows can't lock the keys: only the mailbox is off, and no password is saved without protection.</summary>
public sealed class MailKeysTests
{
    private const string Password = "M4ilbox-Never-Saved";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Without_protection_only_the_mailbox_is_off(bool windowsRefuses)
    {
        using var lab = new MailLab();
        await using var factory = new BragaDeskApiFactory { Mail = lab };
        var file = string.Empty;
        if (windowsRefuses)
        {
            factory.Change = services => services.Configure<KeyManagementOptions>(o => o.XmlEncryptor = new Refuses());
        }
        else
        {
            // The folder can't be made or written to: there is a file in its place.
            file = Path.GetTempFileName();
            factory.KeysPath = Path.Combine(file, "keys");
        }

        try
        {
            var sam = await TeamWorld.SamAsync(factory);
            var answer = await sam.Api.SendAsync(HttpMethod.Put, "/api/v1/mailbox", new
            {
                fromName = "Sam", emailAddress = "sam@rivera.example", username = "sam", password = Password,
                smtpHost = "localhost", smtpPort = lab.SmtpPort, imapHost = "localhost", imapPort = lab.ImapPort, saveCopy = false, dailyLimit = 20,
            });

            var problem = await ProblemAsync(answer, HttpStatusCode.Conflict, "mail_not_set_up");
            Assert.Contains("can't protect the password", problem.GetProperty("detail").GetString());
            Assert.Empty(await factory.QueryDbAsync(db => db.Mailboxes.IgnoreQueryFilters().Where(m => m.AccountId == sam.Api.AccountId).ToListAsync()));
            if (Directory.Exists(factory.KeysPath))
            {
                Assert.Empty(Directory.GetFiles(factory.KeysPath)); // not even a key that lies there unlocked
            }

            // Everything else works.
            await sam.Api.GetAsync<MailboxDto>("/api/v1/mailbox");
            var odette = await TeamWorld.OdetteAsync(sam.Api);
            await sam.Api.GetAsync<System.Text.Json.JsonElement>("/api/v1/today");
            await sam.Api.GetAsync<System.Text.Json.JsonElement>($"/api/v1/people/{odette.Id}");
        }
        finally
        {
            if (file.Length > 0)
            {
                File.Delete(file);
            }
        }
    }

    private sealed class Refuses : IXmlEncryptor
    {
        public EncryptedXmlInfo Encrypt(System.Xml.Linq.XElement plaintextElement) => throw new System.Security.Cryptography.CryptographicException("no user profile");
    }
}

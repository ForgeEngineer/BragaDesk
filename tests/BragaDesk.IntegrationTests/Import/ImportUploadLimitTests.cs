using System.Net;
using BragaDesk.IntegrationTests.Auth;
using BragaDesk.IntegrationTests.Crm;

namespace BragaDesk.IntegrationTests.Import;

/// <summary>An upload past the web server's own limit (30 MB), which only Kestrel enforces, not the in-memory test server.</summary>
public sealed class ImportUploadLimitTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    [Fact]
    public async Task A_huge_upload_is_a_client_error_not_a_500()
    {
        using var client = new HttpClient { BaseAddress = new Uri(factory.StartOnRealPort()) };
        client.WithBearer((await AuthHttp.RegisterNewAsync(client)).AccessToken);

        // Kestrel refuses it from the headers alone; a client that waits for "100 Continue" gets to read the answer.
        client.DefaultRequestHeaders.ExpectContinue = true;

        var response = await client.PostAsync("/api/v1/import/companies/preview", new TestFile("huge.csv", new byte[31 * 1024 * 1024]).Form());

        await HttpAssert.ProblemAsync(response, HttpStatusCode.UnprocessableEntity, "validation_failed");
    }
}

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Deals;
using BragaDesk.Application.Features.Import;
using BragaDesk.Application.Features.People;
using BragaDesk.Application.Features.Tasks;
using BragaDesk.Domain.Enums;
using BragaDesk.IntegrationTests.Auth;
using BragaDesk.IntegrationTests.Import;

namespace BragaDesk.IntegrationTests.Crm;

/// <summary>
/// A signed-up user calling the CRM endpoints over real HTTP with the real access token from /auth/register
/// (each instance is a new Account with its Owner).
/// </summary>
internal sealed class CrmApi
{
    private CrmApi(HttpClient http, Guid accountId)
    {
        Http = http;
        AccountId = accountId;
    }

    public HttpClient Http { get; }

    public Guid AccountId { get; }

    public static async Task<CrmApi> SignUpAsync(BragaDeskApiFactory factory, string accountName = "Test Co")
    {
        var client = factory.CreateBareClient();
        var session = await AuthHttp.RegisterNewAsync(client, accountName);
        client.WithBearer(session.AccessToken);
        var me = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/me");
        return new CrmApi(client, me.GetProperty("accountId").GetGuid());
    }

    public static CrmApi ForToken(BragaDeskApiFactory factory, string accessToken, Guid accountId) =>
        new(factory.CreateBareClient().WithBearer(accessToken), accountId);

    public Task<CompanyDto> CreateCompanyAsync(string name = "Acme Roofing", object? extra = null) =>
        PostAsync<CompanyDto>("/api/v1/companies", Merge(new { name }, extra));

    public Task<PersonDto> CreatePersonAsync(string name = "Mike Jones", Guid? companyId = null, object? extra = null) =>
        PostAsync<PersonDto>("/api/v1/people", Merge(new { name, companyId }, extra));

    public Task<DealDto> CreateDealAsync(string title = "Roof repair", Guid? companyId = null, Guid? personId = null, object? extra = null) =>
        PostAsync<DealDto>("/api/v1/deals", Merge(new { title, companyId, personId }, extra));

    public Task<ActivityDto> LogAsync(
        ActivityType type = ActivityType.Call,
        ActivityDirection direction = ActivityDirection.Outbound,
        string summary = "Talked to them",
        Guid? companyId = null,
        Guid? personId = null,
        Guid? dealId = null,
        DateTime? occurredUtc = null) =>
        PostAsync<ActivityDto>("/api/v1/activities", new { type, direction, summary, companyId, personId, dealId, occurredUtc });

    public Task<TaskDto> CreateTaskAsync(string title = "Send the quote", DateOnly? dueOn = null, Guid? companyId = null, Guid? personId = null, Guid? dealId = null) =>
        PostAsync<TaskDto>("/api/v1/tasks", new { title, dueOn, companyId, personId, dealId });

    public Task<HttpResponseMessage> PreviewImportAsync(TestFile file, string? extraTag = null) => UploadAsync("preview", file, extraTag);

    /// <summary>/import/companies/{step} with everything the import screen can send.</summary>
    public Task<HttpResponseMessage> UploadAsync(string step, TestFile file, string? extraTag = null, string? fileHash = null, string? sheet = null, string? mapping = null) =>
        Http.PostAsync($"/api/v1/import/companies/{step}", file.Form(extraTag, fileHash, sheet, mapping));

    public Task<HttpResponseMessage> ConfirmImportAsync(TestFile file, string? fileHash, string? extraTag = null) =>
        Http.PostAsync("/api/v1/import/companies/confirm", file.Form(extraTag, fileHash));

    /// <summary>Preview, then confirm with the hash the preview returned.</summary>
    public async Task<CompanyImportReport> ImportAsync(TestFile file, string? extraTag = null)
    {
        var preview = await ReportAsync(await PreviewImportAsync(file, extraTag));
        return await ReportAsync(await ConfirmImportAsync(file, preview.FileHash, extraTag));
    }

    public async Task<CompanyImportReport> ReportAsync(HttpResponseMessage response)
    {
        await Http.ExpectAsync(response, HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<CompanyImportReport>())!;
    }

    public async Task<T> PostAsync<T>(string url, object body)
    {
        var response = await Http.PostAsJsonAsync(url, body);
        await Http.ExpectAsync(response, HttpStatusCode.Created);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    public async Task<T> GetAsync<T>(string url)
    {
        var response = await Http.GetAsync(url);
        await Http.ExpectAsync(response, HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    public async Task<T> SendOkAsync<T>(HttpMethod method, string url, object? body = null)
    {
        var response = await SendAsync(method, url, body);
        await Http.ExpectAsync(response, HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    public Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object? body = null) =>
        Http.SendAsync(new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) });

    // Shallow merge of two anonymous objects into one JSON object.
    private static Dictionary<string, object?> Merge(object first, object? second)
    {
        var result = new Dictionary<string, object?>();
        foreach (var source in new[] { first, second }.Where(o => o is not null))
        {
            foreach (var property in source!.GetType().GetProperties())
            {
                result[property.Name] = property.GetValue(source);
            }
        }

        return result;
    }
}

internal static class HttpAssert
{
    /// <summary>Asserts the status, showing the body when it differs (ProblemDetails explain why).</summary>
    public static async Task ExpectAsync(this HttpClient _, HttpResponseMessage response, HttpStatusCode expected)
    {
        if (response.StatusCode != expected)
        {
            var body = await response.Content.ReadAsStringAsync();
            Assert.Fail($"Expected {(int)expected} {expected} from {response.RequestMessage?.Method} {response.RequestMessage?.RequestUri?.PathAndQuery} but got {(int)response.StatusCode}: {body}");
        }
    }

    /// <summary>Asserts a ProblemDetails response with the given status and stable code; returns it.</summary>
    public static async Task<JsonElement> ProblemAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"Expected {(int)status} but got {(int)response.StatusCode}: {body}");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = JsonDocument.Parse(body).RootElement;
        Assert.Equal(code, problem.GetProperty("code").GetString());
        return problem;
    }
}

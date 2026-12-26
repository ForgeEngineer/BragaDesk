using System.Net;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.AccountSettings;
using BragaDesk.Application.Features.Messages;
using BragaDesk.Application.Features.Templates;
using BragaDesk.Domain.Enums;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Crm;

public sealed class TemplateEndpointsTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    private const string Url = "/api/v1/templates";
    private const string OptOut = "Not interested? Reply \"no thanks\" and I won't write again.";

    [Fact]
    public async Task Templates_are_created_changed_listed_and_deleted()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var linkedIn = await api.PostAsync<MessageTemplateDto>(Url, new { name = "A note", channel = 2, body = "Hi {FirstName}" });
        var email = await api.PostAsync<MessageTemplateDto>(Url, new { name = "Hello", channel = 1, subject = "Hi", body = "Hi {FirstName}" });

        Assert.Equal([email.Id, linkedIn.Id], (await api.GetAsync<PagedResult<MessageTemplateDto>>(Url)).Items.Select(t => t.Id)); // emails first
        Assert.Equal([linkedIn.Id], (await api.GetAsync<PagedResult<MessageTemplateDto>>($"{Url}?channel=2")).Items.Select(t => t.Id));

        var changed = await api.SendOkAsync<MessageTemplateDto>(HttpMethod.Put, $"{Url}/{email.Id}", new { name = "Hello 2", channel = 1, subject = "Hi {Company}", body = "Hello" });
        Assert.Equal(changed, await api.GetAsync<MessageTemplateDto>($"{Url}/{email.Id}"));

        var problem = await ProblemAsync(
            await api.SendAsync(HttpMethod.Put, $"{Url}/{email.Id}", new { name = "Hello", channel = 1, subject = "Hi", body = "Dear {LastName}" }),
            HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.Contains("{LastName} is not a placeholder", problem.GetProperty("errors").GetProperty("body")[0].GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await api.SendAsync(HttpMethod.Delete, $"{Url}/{email.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Http.GetAsync($"{Url}/{email.Id}")).StatusCode);
    }

    [Fact]
    public async Task Starters_are_only_for_an_account_without_templates()
    {
        var api = await CrmApi.SignUpAsync(factory);

        Assert.Equal(4, (await api.PostAsync<List<MessageTemplateDto>>($"{Url}/starters", new { })).Count);
        await ProblemAsync(await api.SendAsync(HttpMethod.Post, $"{Url}/starters"), HttpStatusCode.Conflict, "templates_exist");
        Assert.Equal(4, (await api.GetAsync<PagedResult<MessageTemplateDto>>(Url)).TotalCount);
    }

    [Fact]
    public async Task A_filled_email_has_the_names_and_the_footer_comes_apart_from_it()
    {
        var api = await CrmApi.SignUpAsync(factory, "Rivera Co");
        var acme = await api.CreateCompanyAsync("Acme");
        var rod = await api.CreatePersonAsync("Rod (Rodrick) Pennywhistle", acme.Id);
        var email = await api.PostAsync<MessageTemplateDto>(Url, new { name = "E", channel = 1, subject = "For {Company}", body = "Hi {FirstName}, from {MyBusiness}" });
        var linkedIn = await api.PostAsync<MessageTemplateDto>(Url, new { name = "L", channel = 2, body = "Hi {FirstName}" });
        Task<FilledMessageDto> FillAsync(Guid template, string who) => api.GetAsync<FilledMessageDto>($"{Url}/{template}/message?{who}");

        Assert.Equal(
            new FilledMessageDto(MessageChannel.Email, "For Acme", "Hi Rod, from Rivera Co"),
            await FillAsync(email.Id, $"personId={rod.Id}"));
        Assert.Equal("Hello, from Rivera Co", (await FillAsync(email.Id, $"companyId={acme.Id}")).Body);
        Assert.Equal(new FilledMessageDto(MessageChannel.LinkedIn, null, "Hi Rod"), await FillAsync(linkedIn.Id, $"personId={rod.Id}"));

        object Settings(string? postalAddress) => new { timeZoneId = "America/New_York", followUpCadenceDays = 7, followUpMaxAttempts = 3, staleDealDays = 14, postalAddress };
        Assert.Equal("1 Main St\nMapleton", (await api.SendOkAsync<AccountSettingsDto>(HttpMethod.Put, "/api/v1/account/settings", Settings(" 1 Main St\r\nMapleton "))).PostalAddress);
        Assert.Equal($"1 Main St\nMapleton\n\n{OptOut}", (await api.GetAsync<MessageContextDto>($"/api/v1/messages/context?companyId={acme.Id}&personId={rod.Id}")).Footer);
        Assert.Equal("1 Main St\nMapleton", (await api.SendOkAsync<AccountSettingsDto>(HttpMethod.Put, "/api/v1/account/settings", Settings(null))).PostalAddress); // absent: kept
        Assert.Null((await api.SendOkAsync<AccountSettingsDto>(HttpMethod.Put, "/api/v1/account/settings", Settings(""))).PostalAddress);
    }

    [Fact]
    public async Task Nobody_who_is_do_not_contact_gets_a_message()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var template = await api.PostAsync<MessageTemplateDto>(Url, new { name = "L", channel = 2, body = "Hi {FirstName}" });
        var acme = await api.CreateCompanyAsync();
        var mike = await api.CreatePersonAsync("Mike", acme.Id);
        var ana = await api.CreatePersonAsync("Ana", acme.Id);
        Task<HttpResponseMessage> FillAsync(string who) => api.Http.GetAsync($"{Url}/{template.Id}/message?{who}");

        await api.SendAsync(HttpMethod.Put, $"/api/v1/people/{mike.Id}/do-not-contact", new { doNotContact = true });
        await ProblemAsync(await FillAsync($"companyId={acme.Id}&personId={mike.Id}"), HttpStatusCode.Conflict, "do_not_contact");
        Assert.Equal(HttpStatusCode.OK, (await FillAsync($"personId={ana.Id}")).StatusCode);

        await api.SendAsync(HttpMethod.Put, $"/api/v1/companies/{acme.Id}/do-not-contact", new { doNotContact = true });
        await ProblemAsync(await FillAsync($"personId={ana.Id}"), HttpStatusCode.Conflict, "do_not_contact");

        var other = await api.CreateCompanyAsync("Other");
        await ProblemAsync(await FillAsync($"companyId={other.Id}&personId={ana.Id}"), HttpStatusCode.UnprocessableEntity, "person_not_in_company");
        await ProblemAsync(await FillAsync(""), HttpStatusCode.UnprocessableEntity, "validation_failed");
    }
}

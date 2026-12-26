using System.Net;
using System.Text.Json;
using BragaDesk.Application.Features.AccountSettings;
using BragaDesk.Application.Features.Templates;
using BragaDesk.Application.Features.Today;
using BragaDesk.Domain.Enums;
using BragaDesk.IntegrationTests.Email;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Crm;

/// <summary>The introduction, "Getting started" and the numbers in the help.</summary>
public sealed class WelcomeTests(EmailTests.Setup setup) : IClassFixture<EmailTests.Setup>
{
    private const string Steps = "/api/v1/today/getting-started";

    [Fact]
    public async Task The_introduction_and_the_list_are_put_away_for_one_user_only()
    {
        var api = await CrmApi.SignUpAsync(setup.Factory);
        var other = await CrmApi.SignUpAsync(setup.Factory);
        Assert.Equal((false, false), await SeenAsync(api));

        await api.SendOkAsync<JsonElement>(HttpMethod.Post, "/api/v1/auth/me/welcome", new { part = 1 });
        Assert.Equal((true, false), await SeenAsync(api));
        await api.SendOkAsync<JsonElement>(HttpMethod.Post, "/api/v1/auth/me/welcome", new { part = 2 });
        Assert.Equal((true, true), await SeenAsync(api));
        Assert.Equal((false, false), await SeenAsync(other));

        await ProblemAsync(await api.SendAsync(HttpMethod.Post, "/api/v1/auth/me/welcome", new { part = 0 }), HttpStatusCode.UnprocessableEntity, "validation_failed");
    }

    [Fact]
    public async Task Each_step_is_ticked_by_doing_it_and_by_nothing_less()
    {
        var api = await CrmApi.SignUpAsync(setup.Factory);
        var other = await CrmApi.SignUpAsync(setup.Factory);
        var nothing = new GettingStartedDto(false, false, false, false, false);
        Assert.Equal(nothing, await api.GetAsync<GettingStartedDto>(Steps));

        // Starters that nobody opened, and LinkedIn templates, are not a checked email template.
        var starters = await api.PostAsync<List<MessageTemplateDto>>("/api/v1/templates/starters", new { });
        await SaveAsync(api, starters.First(t => t.Channel == MessageChannel.LinkedIn));
        Assert.Equal(nothing, await api.GetAsync<GettingStartedDto>(Steps));

        // Saved as it is: read and found good.
        await SaveAsync(api, starters.First(t => t.Channel == MessageChannel.Email));
        Assert.Equal(nothing with { Template = true }, await api.GetAsync<GettingStartedDto>(Steps));

        var company = await api.CreateCompanyAsync();
        Assert.Equal(nothing with { Template = true, Company = true }, await api.GetAsync<GettingStartedDto>(Steps));

        // A note, and a call from them, are not "contact someone".
        await api.LogAsync(ActivityType.Note, ActivityDirection.Internal, companyId: company.Id);
        await api.LogAsync(ActivityType.Call, ActivityDirection.Inbound, companyId: company.Id);
        Assert.False((await api.GetAsync<GettingStartedDto>(Steps)).Contact);
        await api.LogAsync(ActivityType.Call, ActivityDirection.Outbound, companyId: company.Id);
        Assert.True((await api.GetAsync<GettingStartedDto>(Steps)).Contact);

        await CaptureEndpointsTests.SettingsAsync(api, new { postalAddress = "12 Main St\nSpringfield, NC 28000" });
        Assert.True((await api.GetAsync<GettingStartedDto>(Steps)).Address);

        await api.SendOkAsync<JsonElement>(HttpMethod.Put, "/api/v1/mailbox", new
        {
            fromName = "Pat Owner", emailAddress = "me@corner.example", username = "me@corner.example", password = MailLab.Password,
            smtpHost = "localhost", smtpPort = setup.Lab.SmtpPort, imapHost = "localhost", imapPort = setup.Lab.ImapPort, saveCopy = true, dailyLimit = 20,
        });
        Assert.Equal(new GettingStartedDto(true, true, true, true, true), await api.GetAsync<GettingStartedDto>(Steps));
        Assert.Equal(nothing, await other.GetAsync<GettingStartedDto>(Steps));
    }

    [Fact]
    public async Task The_numbers_in_the_help_follow_the_settings()
    {
        var api = await CrmApi.SignUpAsync(setup.Factory);
        var before = await api.GetAsync<HelpNumbersDto>("/api/v1/account/settings/help-numbers");
        await api.SendOkAsync<JsonElement>(HttpMethod.Put, "/api/v1/account/settings", new
        {
            timeZoneId = "America/New_York", followUpCadenceDays = 9, followUpMaxAttempts = 4, staleDealDays = 21, dailyNewContacts = 8,
        });

        Assert.Equal(
            before with { FollowUpDays = 9, MaxTries = 4, QuietDealDays = 21, NewPeopleADay = 8 },
            await api.GetAsync<HelpNumbersDto>("/api/v1/account/settings/help-numbers"));
    }

    private static Task<MessageTemplateDto> SaveAsync(CrmApi api, MessageTemplateDto t) =>
        api.SendOkAsync<MessageTemplateDto>(HttpMethod.Put, $"/api/v1/templates/{t.Id}", new { t.Name, t.Channel, t.Subject, t.Body });

    private static async Task<(bool Introduction, bool List)> SeenAsync(CrmApi api)
    {
        var me = await api.GetAsync<JsonElement>("/api/v1/auth/me");
        return (me.GetProperty("introductionSeen").GetBoolean(), me.GetProperty("gettingStartedHidden").GetBoolean());
    }
}

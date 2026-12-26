using System.Net;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Common.Tags;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Features.Auth;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.People;
using BragaDesk.Application.Features.Tasks;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Crm;

/// <summary>What batch 6A added to the API for the PWA.</summary>
public sealed class PwaSupportEndpointsTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    private const string WithFollowUp = "/api/v1/activities/with-follow-up";

    // ---- Tags ------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Company_tags_are_counted_most_used_first_and_stay_in_the_account()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var stranger = await CrmApi.SignUpAsync(factory);
        await stranger.CreateCompanyAsync("Theirs", new { tags = new[] { "theirs", "roofing" } });
        await api.CreateCompanyAsync("A", new { tags = new[] { "juniper county", "roofing" } });
        await api.CreateCompanyAsync("B", new { tags = new[] { "roofing", "juniper county" } });
        await api.CreateCompanyAsync("C", new { tags = new[] { "roofing" } });
        await api.CreateCompanyAsync("D", new { tags = new[] { "bakery" } });
        await api.CreateCompanyAsync("No tags");
        var gone = await api.CreateCompanyAsync("Gone", new { tags = new[] { "roofing", "gone" } });
        await api.SendAsync(HttpMethod.Delete, $"/api/v1/companies/{gone.Id}");

        var tags = await api.GetAsync<List<TagCount>>("/api/v1/companies/tags");

        Assert.Equal([new("roofing", 3), new("juniper county", 2), new("bakery", 1)], tags);
        foreach (var tag in tags)
        {
            var filtered = await api.GetAsync<PagedResult<CompanyDto>>($"/api/v1/companies?tag={Uri.EscapeDataString(tag.Tag)}");
            Assert.Equal(tag.Count, filtered.TotalCount);
        }
    }

    [Fact]
    public async Task People_tags_are_counted_and_stay_in_the_account()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var stranger = await CrmApi.SignUpAsync(factory);
        await stranger.CreatePersonAsync("Theirs", extra: new { tags = new[] { "theirs" } });
        await api.CreatePersonAsync("A", extra: new { tags = new[] { "vip", "golf" } });
        await api.CreatePersonAsync("B", extra: new { tags = new[] { "vip" } });

        Assert.Equal([new("vip", 2), new("golf", 1)], await api.GetAsync<List<TagCount>>("/api/v1/people/tags"));
    }

    [Theory]
    [InlineData("/api/v1/companies/tags")]
    [InlineData("/api/v1/people/tags")]
    public async Task Tags_need_a_signed_in_user_and_are_empty_for_a_new_account(string url)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateBareClient().GetAsync(url)).StatusCode);
        Assert.Empty(await (await CrmApi.SignUpAsync(factory)).GetAsync<List<TagCount>>(url));
    }

    // ---- Company rows ------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_primary_contact_carries_what_the_one_tap_buttons_need()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();
        var ana = await api.CreatePersonAsync("Ana", company.Id, new { email = "ana@acme.example", phone = "704-555-0100", linkedInUrl = "https://l.example/ana" });
        await api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{company.Id}/primary-contact", new { personId = ana.Id });
        await api.SendOkAsync<PersonDto>(HttpMethod.Put, $"/api/v1/people/{ana.Id}/do-not-contact", new { doNotContact = true });

        var expected = new PrimaryContactDto(ana.Id, "Ana", null, "ana@acme.example", "704-555-0100", "https://l.example/ana", true);
        Assert.Equal(expected, (await api.GetAsync<PagedResult<CompanyDto>>("/api/v1/companies")).Items.Single().PrimaryContact);
        Assert.Equal(expected, (await api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{company.Id}")).Company.PrimaryContact);
    }

    // ---- Tasks -------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Tasks_carry_the_names_of_their_links_in_lists_and_after_every_edit()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync("Acme");
        var person = await api.CreatePersonAsync("Ana", company.Id);
        var created = await api.CreateTaskAsync("Call", companyId: company.Id, personId: person.Id);
        var url = $"/api/v1/tasks/{created.Id}";

        TaskDto[] all =
        [
            created,
            await api.GetAsync<TaskDto>(url),
            (await api.GetAsync<PagedResult<TaskDto>>("/api/v1/tasks")).Items.Single(),
            await api.SendOkAsync<TaskDto>(HttpMethod.Put, $"{url}/title", new { title = "Call again" }),
            await api.SendOkAsync<TaskDto>(HttpMethod.Put, $"{url}/due-on", new { dueOn = "2027-01-05" }),
            await api.SendOkAsync<TaskDto>(HttpMethod.Post, $"{url}/complete"),
            await api.SendOkAsync<TaskDto>(HttpMethod.Post, $"{url}/reopen"),
        ];
        Assert.All(all, t => Assert.Equal(("Acme", "Ana"), (t.CompanyName, t.PersonName)));

        var personal = await api.CreateTaskAsync("Renew license");
        Assert.Equal((null, null), (personal.CompanyName, personal.PersonName));
    }

    [Fact]
    public async Task Related_adds_the_tasks_of_the_companys_people_and_deals()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync("Acme");
        var other = await api.CreateCompanyAsync("Other");
        var person = await api.CreatePersonAsync("Ana", company.Id);
        var deal = await api.CreateDealAsync("Roof", company.Id);
        await api.CreateTaskAsync("direct", new DateOnly(2027, 1, 1), companyId: company.Id);
        await api.CreateTaskAsync("person", new DateOnly(2027, 1, 2), personId: person.Id);
        await api.CreateTaskAsync("deal", new DateOnly(2027, 1, 3), dealId: deal.Id);
        await api.CreateTaskAsync("other", companyId: other.Id);
        await api.CreateTaskAsync("personal");

        async Task<IEnumerable<string>> TitlesAsync(string query) =>
            (await api.GetAsync<PagedResult<TaskDto>>($"/api/v1/tasks?{query}")).Items.Select(t => t.Title);

        Assert.Equal(["direct"], await TitlesAsync($"companyId={company.Id}"));
        Assert.Equal(["direct", "person", "deal"], await TitlesAsync($"companyId={company.Id}&related=true"));

        var stranger = await CrmApi.SignUpAsync(factory);
        Assert.Empty((await stranger.GetAsync<PagedResult<TaskDto>>($"/api/v1/tasks?companyId={company.Id}&related=true")).Items);
    }

    // ---- Activity with a follow-up -------------------------------------------------------------------------------------

    [Fact]
    public async Task Follow_up_is_due_the_accounts_today_plus_its_cadence()
    {
        var api = await CrmApi.SignUpAsync(factory);
        await api.SendOkAsync<object>(HttpMethod.Put, "/api/v1/account/settings", new
        {
            timeZoneId = "America/New_York", followUpCadenceDays = 5, followUpMaxAttempts = 3, staleDealDays = 14,
        });
        var company = await api.CreateCompanyAsync("Acme");
        var person = await api.CreatePersonAsync("Ana", company.Id);

        ActivityWithFollowUpDto result;
        try
        {
            // Already the 23rd in UTC, still the 22nd in New York.
            factory.Clock.Set(new DateTime(2026, 12, 23, 3, 30, 0, DateTimeKind.Utc));
            result = await api.PostAsync<ActivityWithFollowUpDto>(WithFollowUp, Call(new { companyId = company.Id, personId = person.Id }));
        }
        finally
        {
            factory.Clock.Reset();
        }

        Assert.Equal(new DateOnly(2026, 12, 27), result.FollowUp.DueOn);
        Assert.Equal("Follow up with Ana", result.FollowUp.Title);
        Assert.Equal((company.Id, person.Id), (result.FollowUp.CompanyId, result.FollowUp.PersonId));
        Assert.Equal((company.Id, person.Id), (result.Activity.CompanyId, result.Activity.PersonId));

        var row = (await api.GetAsync<PagedResult<CompanyDto>>("/api/v1/companies?view=waitingOnReply")).Items.Single();
        Assert.Equal(new NextStepDto(result.FollowUp.Id, "Follow up with Ana", new DateOnly(2026, 12, 27)), row.NextStep);
    }

    [Fact]
    public async Task Follow_up_takes_a_given_date_and_title_and_names_what_it_is_linked_to()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync("Acme");
        var deal = await api.CreateDealAsync("Roof repair", company.Id);

        var given = await api.PostAsync<ActivityWithFollowUpDto>(WithFollowUp, Call(new { companyId = company.Id, followUpTitle = " Send photos ", followUpOn = "2027-02-03" }));
        Assert.Equal(("Send photos", new DateOnly(2027, 2, 3)), (given.FollowUp.Title, given.FollowUp.DueOn));

        Assert.Equal("Follow up with Acme", (await api.PostAsync<ActivityWithFollowUpDto>(WithFollowUp, Call(new { companyId = company.Id }))).FollowUp.Title);
        Assert.Equal("Follow up with Roof repair", (await api.PostAsync<ActivityWithFollowUpDto>(WithFollowUp, Call(new { dealId = deal.Id }))).FollowUp.Title);

        var longName = await api.CreateCompanyAsync(new string('x', 200));
        Assert.Equal(TaskItem.TitleMaxLength, (await api.PostAsync<ActivityWithFollowUpDto>(WithFollowUp, Call(new { companyId = longName.Id }))).FollowUp.Title.Length);
    }

    [Fact]
    public async Task When_anything_is_wrong_neither_the_activity_nor_the_follow_up_is_saved()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var stranger = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();
        var blocked = await api.CreateCompanyAsync("Stop", new { doNotContact = true });
        var employee = await api.CreatePersonAsync("Employee", blocked.Id);
        var theirs = await stranger.CreateCompanyAsync();

        async Task<HttpResponseMessage> SendAsync(object body) => await api.Http.PostAsJsonAsync(WithFollowUp, body);

        await ProblemAsync(await SendAsync(Call(new { companyId = theirs.Id })), HttpStatusCode.NotFound, "not_found");
        await ProblemAsync(await SendAsync(Call(new { companyId = blocked.Id })), HttpStatusCode.Conflict, "do_not_contact");
        await ProblemAsync(await SendAsync(Call(new { personId = employee.Id }, ActivityDirection.Inbound)), HttpStatusCode.Conflict, "do_not_contact");
        await ProblemAsync(await SendAsync(Call(new { })), HttpStatusCode.UnprocessableEntity, "validation_failed");
        await ProblemAsync(await SendAsync(Call(new { companyId = company.Id }, ActivityDirection.Internal)), HttpStatusCode.UnprocessableEntity, "validation_failed");
        await ProblemAsync(await SendAsync(Call(new { companyId = company.Id, followUpTitle = new string('x', 201) })), HttpStatusCode.UnprocessableEntity, "validation_failed");

        // PostgreSQL itself refuses this title (a NUL character), after the activity row was sent: the save rolls back.
        Assert.Equal(HttpStatusCode.InternalServerError, (await SendAsync(Call(new { companyId = company.Id, followUpTitle = "bad\0title" }))).StatusCode);

        Assert.Equal(0, (await api.GetAsync<PagedResult<ActivityDto>>("/api/v1/activities")).TotalCount);
        Assert.Equal(0, (await api.GetAsync<PagedResult<TaskDto>>("/api/v1/tasks")).TotalCount);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateBareClient().PostAsJsonAsync(WithFollowUp, Call(new { companyId = company.Id }))).StatusCode);
    }

    private static Dictionary<string, object?> Call(object extra, ActivityDirection direction = ActivityDirection.Outbound)
    {
        var body = new Dictionary<string, object?> { ["type"] = ActivityType.Call, ["direction"] = direction, ["summary"] = "Called, no answer" };
        foreach (var property in extra.GetType().GetProperties())
        {
            body[property.Name] = property.GetValue(extra);
        }

        return body;
    }
}

/// <summary>GET /auth/registration, open and closed.</summary>
public sealed class RegistrationStatusTests
{
    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public async Task Tells_anonymous_callers_whether_registration_is_open(string setting, bool open)
    {
        using var factory = new BragaDeskApiFactory();
        factory.Settings["Auth:AllowRegistration"] = setting;

        var body = await factory.CreateBareClient().GetFromJsonAsync<RegistrationDto>("/api/v1/auth/registration");

        Assert.Equal(new RegistrationDto(open, 12), body);
    }
}

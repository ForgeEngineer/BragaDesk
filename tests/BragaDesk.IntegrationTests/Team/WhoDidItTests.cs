using System.Net;
using System.Text.Json;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Deals;
using BragaDesk.Application.Features.People;
using BragaDesk.Application.Features.Tasks;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Persistence;
using BragaDesk.IntegrationTests.Crm;
using BragaDesk.IntegrationTests.Import;
using BragaDesk.IntegrationTests.Persistence;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;
using static BragaDesk.IntegrationTests.Team.TeamWorld;

namespace BragaDesk.IntegrationTests.Team;

/// <summary>Who did what, whose task it is, and who is in charge.</summary>
public sealed class WhoDidItTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    private static async Task<Guid?> InChargeAsync(CrmApi api, Guid companyId) =>
        (await api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{companyId}")).Company.InChargeUserId;

    private static async Task<string[]> NamesAsync(CrmApi api, string filter) =>
        (await api.GetAsync<PagedResult<CompanyDto>>($"/api/v1/companies?{filter}")).Items.Select(c => c.Name).ToArray();

    // ---- Who did it ----

    [Fact]
    public async Task Activities_and_tasks_keep_the_signed_in_user_whatever_the_request_says()
    {
        var (sam, ana) = await TeamAsync(factory);
        var company = await sam.Api.CreateCompanyAsync();
        var activity = await ana.Api.PostAsync<ActivityDto>(
            "/api/v1/activities", new { type = 1, direction = 1, summary = "Called", companyId = company.Id, byUserId = sam.Id, userId = sam.Id });
        Assert.Equal(ana.Id, activity.ByUserId);

        var task = await ana.Api.PostAsync<TaskDto>("/api/v1/tasks", new { title = "Quote", companyId = company.Id, createdByUserId = sam.Id, completedByUserId = sam.Id });
        Assert.Equal((ana.Id, ana.Id, null), (task.CreatedByUserId, task.AssignedToUserId, task.CompletedByUserId));

        var done = await sam.Api.SendOkAsync<TaskDto>(HttpMethod.Post, $"/api/v1/tasks/{task.Id}/complete");
        Assert.Equal((ana.Id, sam.Id), (done.CreatedByUserId, done.CompletedByUserId));
        Assert.Null((await sam.Api.SendOkAsync<TaskDto>(HttpMethod.Post, $"/api/v1/tasks/{task.Id}/reopen")).CompletedByUserId);

        var seen = Assert.Single((await sam.Api.GetAsync<PagedResult<ActivityDto>>($"/api/v1/companies/{company.Id}/timeline")).Items);
        Assert.Equal(ana.Id, seen.ByUserId);
    }

    [Fact]
    public async Task Activities_can_be_filtered_by_who()
    {
        var (sam, ana) = await TeamAsync(factory);
        var company = await sam.Api.CreateCompanyAsync();
        await sam.Api.LogAsync(summary: "Sams", companyId: company.Id);
        await ana.Api.LogAsync(summary: "Anas", companyId: company.Id);

        async Task<string[]> By(Guid user) =>
            (await sam.Api.GetAsync<PagedResult<ActivityDto>>($"/api/v1/activities?by={user}")).Items.Select(a => a.Summary).ToArray();
        Assert.Equal(["Sams"], await By(sam.Id));
        Assert.Equal(["Anas"], await By(ana.Id));
    }

    [Fact]
    public async Task An_import_was_done_by_nobody_and_puts_nobody_in_charge()
    {
        var (sam, _) = await TeamAsync(factory);
        await sam.Api.ImportAsync(new TestFile("a.csv", "Company,Why contact\nImported One,A reason\n"u8.ToArray()));

        var company = Assert.Single((await sam.Api.GetAsync<PagedResult<CompanyDto>>("/api/v1/companies")).Items);
        Assert.Null(company.InChargeUserId);
        var note = Assert.Single((await sam.Api.GetAsync<PagedResult<ActivityDto>>("/api/v1/activities")).Items);
        Assert.Equal((true, null), (note.IsImported, note.ByUserId));
    }

    [Fact]
    public async Task The_database_refuses_to_lose_who_did_it()
    {
        var (sam, ana) = await TeamAsync(factory);
        await ana.Api.LogAsync(companyId: (await sam.Api.CreateCompanyAsync()).Id);

        await using var db = TestDb.CreateContext(accountId: null);
        await db.RefreshTokens.Where(t => t.UserId == ana.Id).ExecuteDeleteAsync();
        var refused = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => db.Users.Where(u => u.Id == ana.Id).ExecuteDeleteAsync());
        Assert.Contains(refused.SqlState, new[] { Npgsql.PostgresErrorCodes.RestrictViolation, Npgsql.PostgresErrorCodes.ForeignKeyViolation });
    }

    [Fact]
    public async Task Me_lists_the_team_and_one_user_is_a_team_of_one()
    {
        var alone = await SamAsync(factory);
        Assert.Equal(1, (await alone.Api.GetAsync<JsonElement>("/api/v1/auth/me")).GetProperty("team").GetArrayLength());

        var (_, ana) = await TeamAsync(factory);
        var team = (await ana.Api.GetAsync<JsonElement>("/api/v1/auth/me")).GetProperty("team").EnumerateArray().ToList();
        Assert.Equal(["Ana", "Sam"], team.Select(m => m.GetProperty("name").GetString()!));
        Assert.All(team, m => Assert.Equal(["id", "name"], m.EnumerateObject().Select(p => p.Name))); // no addresses
    }

    // ---- Tasks ----

    [Fact]
    public async Task A_task_can_be_given_to_a_teammate_and_to_nobody_else()
    {
        var (sam, ana) = await TeamAsync(factory);
        var stranger = await SamAsync(factory, "Other Co");
        var task = await sam.Api.CreateTaskAsync();
        var given = await sam.Api.SendOkAsync<TaskDto>(HttpMethod.Put, $"/api/v1/tasks/{task.Id}/assigned-to", new { userId = ana.Id });
        Assert.Equal((sam.Id, ana.Id), (given.CreatedByUserId, given.AssignedToUserId));
        Assert.Equal(ana.Id, (await sam.Api.PostAsync<TaskDto>("/api/v1/tasks", new { title = "x", assignedToUserId = ana.Id })).AssignedToUserId);

        await ProblemAsync(await sam.Api.SendAsync(HttpMethod.Put, $"/api/v1/tasks/{task.Id}/assigned-to", new { userId = stranger.Id }), HttpStatusCode.NotFound, "not_found");
        await ProblemAsync(await sam.Api.Http.PostAsJsonAsync("/api/v1/tasks", new { title = "x", assignedToUserId = stranger.Id }), HttpStatusCode.NotFound, "not_found");
        await ProblemAsync(await stranger.Api.SendAsync(HttpMethod.Put, $"/api/v1/tasks/{task.Id}/assigned-to", new { userId = stranger.Id }), HttpStatusCode.NotFound, "not_found");
    }

    // ---- In charge ----

    [Fact]
    public async Task The_first_real_contact_puts_that_user_in_charge_and_a_later_one_does_not()
    {
        var (sam, ana) = await TeamAsync(factory);
        var company = await sam.Api.CreateCompanyAsync();
        var odette = await sam.Api.CreatePersonAsync("Odette", company.Id);

        await sam.Api.LogAsync(ActivityType.Note, ActivityDirection.Internal, companyId: company.Id);
        await sam.Api.LogAsync(ActivityType.Call, ActivityDirection.Inbound, companyId: company.Id);
        Assert.Null(await InChargeAsync(sam.Api, company.Id));

        var changed = (await sam.Api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{company.Id}")).Company.UpdatedUtc;
        await ana.Api.LogAsync(personId: odette.Id); // with a person of the company
        Assert.Equal(ana.Id, await InChargeAsync(sam.Api, company.Id));
        Assert.Equal(changed, (await sam.Api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{company.Id}")).Company.UpdatedUtc);
        Assert.Equal(ana.Id, (await sam.Api.GetAsync<PersonDto>($"/api/v1/people/{odette.Id}")).InChargeUserId);

        await sam.Api.LogAsync(companyId: company.Id);
        Assert.Equal(ana.Id, await InChargeAsync(sam.Api, company.Id));
    }

    [Fact]
    public async Task A_person_without_a_company_and_a_deal_follow_the_same_rule()
    {
        var (sam, ana) = await TeamAsync(factory);
        var alone = await sam.Api.CreatePersonAsync("Odette");
        var deal = await sam.Api.CreateDealAsync(personId: alone.Id);
        Assert.Null(deal.InChargeUserId);

        await ana.Api.LogAsync(dealId: deal.Id); // only on the deal
        Assert.Equal(ana.Id, (await sam.Api.GetAsync<PersonDto>($"/api/v1/people/{alone.Id}")).InChargeUserId);
        Assert.Equal(ana.Id, (await sam.Api.GetAsync<DealDto>($"/api/v1/deals/{deal.Id}")).InChargeUserId);
        Assert.Equal(1, (await sam.Api.GetAsync<PagedResult<DealDto>>($"/api/v1/deals?inCharge={ana.Id}")).TotalCount);
        Assert.Equal(0, (await sam.Api.GetAsync<PagedResult<DealDto>>("/api/v1/deals?inCharge=me")).TotalCount);
        Assert.Equal(1, (await ana.Api.GetAsync<JsonElement>("/api/v1/deals/board?inCharge=me")).GetProperty("columns")[0].GetProperty("count").GetInt32());
        Assert.Equal(0, (await sam.Api.GetAsync<JsonElement>("/api/v1/deals/board?inCharge=me")).GetProperty("columns")[0].GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task Anyone_on_the_team_can_change_it_also_to_nobody()
    {
        var (sam, ana) = await TeamAsync(factory);
        var company = await sam.Api.CreateCompanyAsync();
        var url = $"/api/v1/companies/{company.Id}/in-charge";

        Assert.Equal(sam.Id, (await ana.Api.SendOkAsync<CompanyDto>(HttpMethod.Put, url, new { userId = sam.Id })).InChargeUserId);
        Assert.Null((await sam.Api.SendOkAsync<CompanyDto>(HttpMethod.Put, url, new { userId = (Guid?)null })).InChargeUserId);

        var atCompany = await sam.Api.CreatePersonAsync("Odette", company.Id);
        await ProblemAsync(
            await sam.Api.SendAsync(HttpMethod.Put, $"/api/v1/people/{atCompany.Id}/in-charge", new { userId = ana.Id }),
            HttpStatusCode.UnprocessableEntity, "in_charge_from_company");
        var alone = await sam.Api.CreatePersonAsync("Milo");
        Assert.Equal(ana.Id, (await sam.Api.SendOkAsync<PersonDto>(HttpMethod.Put, $"/api/v1/people/{alone.Id}/in-charge", new { userId = ana.Id })).InChargeUserId);
    }

    [Fact]
    public async Task Another_account_is_never_in_charge_never_in_a_filter_and_never_named()
    {
        var (sam, ana) = await TeamAsync(factory);
        var stranger = await SamAsync(factory, "Other Co");
        var company = await sam.Api.CreateCompanyAsync();
        await ana.Api.LogAsync(companyId: company.Id);
        var alone = await sam.Api.CreatePersonAsync("Milo");

        foreach (var url in new[] { $"companies/{company.Id}/in-charge", $"people/{alone.Id}/in-charge" })
        {
            await ProblemAsync(await sam.Api.SendAsync(HttpMethod.Put, $"/api/v1/{url}", new { userId = stranger.Id }), HttpStatusCode.NotFound, "not_found");
            await ProblemAsync(await stranger.Api.SendAsync(HttpMethod.Put, $"/api/v1/{url}", new { userId = stranger.Id }), HttpStatusCode.NotFound, "not_found");
        }

        Assert.Equal(ana.Id, await InChargeAsync(sam.Api, company.Id));
        await stranger.Api.CreateCompanyAsync("Theirs");
        Assert.Empty(await NamesAsync(stranger.Api, $"inCharge={ana.Id}"));
        Assert.Empty(await NamesAsync(sam.Api, $"inCharge={stranger.Id}"));
        Assert.Empty((await stranger.Api.GetAsync<PagedResult<ActivityDto>>($"/api/v1/activities?by={ana.Id}")).Items);
        Assert.DoesNotContain("Ana", await stranger.Api.Http.GetStringAsync("/api/v1/auth/me"));
        await ProblemAsync(await stranger.Api.Http.GetAsync($"/api/v1/messages/contact-check?companyId={company.Id}"), HttpStatusCode.NotFound, "not_found");
        await ProblemAsync(await sam.Api.Http.GetAsync("/api/v1/companies?inCharge=somebody"), HttpStatusCode.UnprocessableEntity, "validation_failed");
    }

    [Fact]
    public async Task Mine_nobodys_and_one_persons_in_every_list_and_count()
    {
        var (sam, ana) = await TeamAsync(factory);
        foreach (var (name, user) in new[] { ("Anas", (Guid?)ana.Id), ("Free", null), ("Sams", sam.Id) })
        {
            var company = await sam.Api.CreateCompanyAsync(name, new { tags = new[] { name.ToLowerInvariant() } });
            await sam.Api.CreatePersonAsync($"P {name}", company.Id);
            await sam.Api.CreateDealAsync($"D {name}", company.Id);
            await sam.Api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{company.Id}/in-charge", new { userId = user });
        }

        foreach (var (filter, name) in new[] { ("me", "Sams"), ("nobody", "Free"), (ana.Id.ToString(), "Anas") })
        {
            Assert.Equal([name], await NamesAsync(sam.Api, $"inCharge={filter}"));
            Assert.Equal([$"P {name}"], (await sam.Api.GetAsync<PagedResult<PersonDto>>($"/api/v1/people?inCharge={filter}")).Items.Select(p => p.Name));
            Assert.Equal([$"D {name}"], (await sam.Api.GetAsync<PagedResult<DealDto>>($"/api/v1/deals?inCharge={filter}")).Items.Select(d => d.Title));
            Assert.Equal(1, (await sam.Api.GetAsync<JsonElement>($"/api/v1/companies/view-counts?inCharge={filter}")).GetProperty("all").GetInt32());
        }

        Assert.Equal(["Anas", "Free", "Sams"], await NamesAsync(sam.Api, ""));
    }
}

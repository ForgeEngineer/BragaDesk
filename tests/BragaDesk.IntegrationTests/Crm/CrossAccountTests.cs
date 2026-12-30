using System.Net;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Deals;
using BragaDesk.Application.Features.People;
using BragaDesk.Application.Features.Tasks;
using BragaDesk.Application.Features.Templates;
using BragaDesk.Domain.Enums;

namespace BragaDesk.IntegrationTests.Crm;

/// <summary>
/// CLAUDE.md §8: every id the client sends is ownership-checked. Another account's id — in a body or in the route —
/// returns 404 and changes nothing, in either account.
/// </summary>
public sealed class CrossAccountTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    [Fact]
    public async Task Foreign_ids_in_request_bodies_return_404_and_create_nothing()
    {
        var (me, mine, theirs) = await ArrangeAsync();
        var before = await CountRowsAsync(me.AccountId);

        (string Url, object Body)[] attempts =
        [
            ("/api/v1/people", new { name = "X", companyId = theirs.Company.Id }),
            ("/api/v1/deals", new { title = "X", companyId = theirs.Company.Id }),
            ("/api/v1/deals", new { title = "X", personId = theirs.Person.Id }),
            ("/api/v1/deals", new { title = "X", companyId = mine.Company.Id, personId = theirs.Person.Id }),
            ("/api/v1/activities", Activity(new { companyId = theirs.Company.Id })),
            ("/api/v1/activities", Activity(new { personId = theirs.Person.Id })),
            ("/api/v1/activities", Activity(new { dealId = theirs.Deal.Id })),
            ("/api/v1/activities", Activity(new { companyId = mine.Company.Id, personId = mine.Person.Id, dealId = theirs.Deal.Id })),
            ("/api/v1/tasks", new { title = "X", companyId = theirs.Company.Id }),
            ("/api/v1/tasks", new { title = "X", personId = theirs.Person.Id }),
            ("/api/v1/tasks", new { title = "X", dealId = theirs.Deal.Id }),
            ("/api/v1/tasks", new { title = "X", companyId = mine.Company.Id, dealId = theirs.Deal.Id }),
            ("/api/v1/activities/opt-out", new { type = ActivityType.Email, summary = "x", companyId = theirs.Company.Id }),
            ("/api/v1/activities/opt-out", new { type = ActivityType.Email, summary = "x", personId = theirs.Person.Id }),
            ("/api/v1/activities/opt-out", new { type = ActivityType.Email, summary = "x", companyId = mine.Company.Id, dealId = theirs.Deal.Id }),
            ("/api/v1/today/snooze", Snooze(theirs.Company.Id, null)),
            ("/api/v1/today/snooze", Snooze(null, theirs.Person.Id)),
            ("/api/v1/today/snooze", Snooze(mine.Company.Id, null, theirs.Task.Id)),
            ("/api/v1/today/end-snooze", new { companyId = theirs.Company.Id }),
            ("/api/v1/today/end-snooze", new { personId = theirs.Person.Id }),
            ("/api/v1/today/end-snooze", new { companyId = mine.Company.Id, tasks = new[] { new { id = theirs.Task.Id, dueOn = (DateOnly?)null } } }),
            ("/api/v1/today/no-reply-needed", new { companyId = theirs.Company.Id, messageId = theirs.Activity.Id }),
            ("/api/v1/today/no-reply-needed", new { personId = theirs.Person.Id, messageId = theirs.Activity.Id }),
            ("/api/v1/today/no-reply-needed", new { companyId = mine.Company.Id, messageId = theirs.Activity.Id }),
            ("/api/v1/today/undo-no-reply-needed", new { companyId = theirs.Company.Id, doneUtc = DateTime.UtcNow }),
            ("/api/v1/today/undo-no-reply-needed", new { personId = theirs.Person.Id, doneUtc = DateTime.UtcNow }),
            ("/api/v1/today/skip", new { companyId = theirs.Company.Id }),
        ];

        foreach (var (url, body) in attempts)
        {
            var response = await me.Http.PostAsJsonAsync(url, body);
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"POST {url} {System.Text.Json.JsonSerializer.Serialize(body)} gave {(int)response.StatusCode}");
        }

        Assert.Equal(before, await CountRowsAsync(me.AccountId));
    }

    [Fact]
    public async Task Moving_a_person_to_a_foreign_company_returns_404_and_keeps_the_person_where_they_were()
    {
        var (me, mine, theirs) = await ArrangeAsync();

        var response = await me.SendAsync(HttpMethod.Put, $"/api/v1/people/{mine.Person.Id}/company", new { companyId = theirs.Company.Id });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var person = await me.GetAsync<PersonDto>($"/api/v1/people/{mine.Person.Id}");
        Assert.Equal(mine.Company.Id, person.CompanyId);
    }

    [Fact]
    public async Task Foreign_route_ids_return_404_and_change_nothing()
    {
        var (me, mine, theirs) = await ArrangeAsync();
        var snapshot = await SnapshotAsync(theirs);

        var c = $"/api/v1/companies/{theirs.Company.Id}";
        var p = $"/api/v1/people/{theirs.Person.Id}";
        var d = $"/api/v1/deals/{theirs.Deal.Id}";
        var t = $"/api/v1/tasks/{theirs.Task.Id}";
        var m = $"/api/v1/templates/{theirs.Template.Id}";
        var myTemplate = await me.PostAsync<MessageTemplateDto>("/api/v1/templates", new { name = "Mine", channel = 2, body = "Hi" });
        (HttpMethod Method, string Url, object? Body)[] calls =
        [
            (HttpMethod.Get, m, null),
            (HttpMethod.Put, m, new { name = "Hacked", channel = 2, body = "Hacked" }),
            (HttpMethod.Delete, m, null),
            (HttpMethod.Get, $"{m}/message?companyId={mine.Company.Id}", null),
            (HttpMethod.Get, $"/api/v1/templates/{myTemplate.Id}/message?companyId={theirs.Company.Id}", null),
            (HttpMethod.Get, $"/api/v1/templates/{myTemplate.Id}/message?personId={theirs.Person.Id}", null),
            (HttpMethod.Get, $"{c}/observation", null),
            (HttpMethod.Put, $"{c}/observation", new { text = "hacked" }),
            (HttpMethod.Post, $"{c}/observation/still-true", null),
            (HttpMethod.Get, $"/api/v1/people/{theirs.Person.Id}/observation", null),
            (HttpMethod.Put, $"/api/v1/people/{theirs.Person.Id}/observation", new { text = "hacked" }),
            (HttpMethod.Get, $"/api/v1/messages/context?companyId={theirs.Company.Id}", null),
            (HttpMethod.Get, $"/api/v1/messages/context?personId={theirs.Person.Id}", null),
            (HttpMethod.Post, "/api/v1/messages/check", new { companyId = theirs.Company.Id, channel = 2, body = "Hi" }),
            (HttpMethod.Get, c, null),
            (HttpMethod.Get, $"{c}/timeline", null),
            (HttpMethod.Put, c, new { name = "Hacked", source = Source.Other }),
            (HttpMethod.Put, $"{c}/status", new { status = RelationshipStatus.NotInterested }),
            (HttpMethod.Put, $"{c}/do-not-contact", new { doNotContact = true }),
            (HttpMethod.Put, $"{c}/tags", new { tags = new[] { "hacked" } }),
            (HttpMethod.Delete, c, null),
            (HttpMethod.Get, p, null),
            (HttpMethod.Put, p, new { name = "Hacked", source = Source.Other }),
            (HttpMethod.Put, $"{p}/company", new { companyId = theirs.Company.Id }),
            (HttpMethod.Delete, $"{p}/company", null),
            (HttpMethod.Put, $"{p}/status", new { status = RelationshipStatus.NotInterested }),
            (HttpMethod.Put, $"{p}/do-not-contact", new { doNotContact = true }),
            (HttpMethod.Put, $"{p}/tags", new { tags = new[] { "hacked" } }),
            (HttpMethod.Delete, p, null),
            (HttpMethod.Get, d, null),
            (HttpMethod.Put, d, new { title = "Hacked", value = 1m }),
            (HttpMethod.Put, $"{d}/stage", new { stage = DealStage.Meeting }),
            (HttpMethod.Post, $"{d}/won", null),
            (HttpMethod.Post, $"{d}/lost", new { reason = "hacked" }),
            (HttpMethod.Post, $"{d}/reopen", new { stage = DealStage.New }),
            (HttpMethod.Delete, d, null),
            (HttpMethod.Delete, $"/api/v1/activities/{theirs.Activity.Id}", null),
            (HttpMethod.Get, t, null),
            (HttpMethod.Put, $"{t}/title", new { title = "Hacked" }),
            (HttpMethod.Put, $"{t}/due-on", new { dueOn = new DateOnly(2030, 1, 1) }),
            (HttpMethod.Post, $"{t}/complete", null),
            (HttpMethod.Post, $"{t}/reopen", null),
            (HttpMethod.Delete, t, null),
        ];

        foreach (var (method, url, body) in calls)
        {
            var response = await me.SendAsync(method, url, body);
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{method} {url} gave {(int)response.StatusCode}");
        }

        Assert.Equal(snapshot, await SnapshotAsync(theirs));
    }

    [Fact]
    public async Task Lists_never_show_another_accounts_rows_even_when_filtering_by_their_ids()
    {
        var (me, mine, theirs) = await ArrangeAsync();

        Assert.Equal([mine.Company.Id], (await me.GetAsync<PagedResult<CompanyDto>>("/api/v1/companies")).Items.Select(x => x.Id));
        Assert.Empty((await me.GetAsync<PagedResult<PersonDto>>($"/api/v1/people?companyId={theirs.Company.Id}")).Items);
        Assert.Empty((await me.GetAsync<PagedResult<DealDto>>($"/api/v1/deals?personId={theirs.Person.Id}")).Items);
        Assert.Empty((await me.GetAsync<PagedResult<ActivityDto>>($"/api/v1/activities?dealId={theirs.Deal.Id}")).Items);
        Assert.Empty((await me.GetAsync<PagedResult<TaskDto>>($"/api/v1/tasks?companyId={theirs.Company.Id}")).Items);
    }

    private static object Snooze(Guid? companyId, Guid? personId, params Guid[] taskIds) =>
        new { companyId, personId, reason = TodayReason.FollowUpDue, untilOn = new DateOnly(2030, 1, 1), taskIds };

    private static object Activity(object links)
    {
        var body = new Dictionary<string, object?>
        {
            ["type"] = ActivityType.Note, ["direction"] = ActivityDirection.Internal, ["summary"] = "x",
        };
        foreach (var property in links.GetType().GetProperties())
        {
            body[property.Name] = property.GetValue(links);
        }

        return body;
    }

    private async Task<(CrmApi Me, Records Mine, Records Theirs)> ArrangeAsync()
    {
        var me = await CrmApi.SignUpAsync(factory, "Mine");
        var them = await CrmApi.SignUpAsync(factory, "Theirs");
        return (me, await CreateRecordsAsync(me), await CreateRecordsAsync(them));
    }

    private static async Task<Records> CreateRecordsAsync(CrmApi api)
    {
        var company = await api.CreateCompanyAsync("Co " + api.AccountId);
        var person = await api.CreatePersonAsync("Person", company.Id);
        var deal = await api.CreateDealAsync("Deal", company.Id, person.Id);
        var activity = await api.LogAsync(companyId: company.Id, personId: person.Id, dealId: deal.Id);
        var task = await api.CreateTaskAsync("Task", new DateOnly(2027, 1, 1), company.Id, person.Id, deal.Id);
        var template = await api.PostAsync<MessageTemplateDto>("/api/v1/templates", new { name = "T", channel = 2, body = "Hi" });
        return new Records(company, person, deal, activity, task, template);
    }

    private Task<int[]> CountRowsAsync(Guid accountId) => factory.QueryDbAsync(async db => new[]
    {
        await db.Companies.IgnoreQueryFilters().CountAsync(x => x.AccountId == accountId),
        await db.People.IgnoreQueryFilters().CountAsync(x => x.AccountId == accountId),
        await db.Deals.IgnoreQueryFilters().CountAsync(x => x.AccountId == accountId),
        await db.Activities.IgnoreQueryFilters().CountAsync(x => x.AccountId == accountId),
        await db.Tasks.IgnoreQueryFilters().CountAsync(x => x.AccountId == accountId),
        await db.Snoozes.IgnoreQueryFilters().CountAsync(x => x.AccountId == accountId),
    });

    // Every column a call above could change, read straight from the database (filters off: a test-only read).
    private Task<string> SnapshotAsync(Records r) => factory.QueryDbAsync(async db =>
    {
        var company = await db.Companies.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == r.Company.Id);
        var person = await db.People.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == r.Person.Id);
        var deal = await db.Deals.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == r.Deal.Id);
        var activity = await db.Activities.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == r.Activity.Id);
        var task = await db.Tasks.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == r.Task.Id);
        var template = await db.MessageTemplates.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == r.Template.Id);
        return string.Join(
            " | ",
            template.Name, template.Body, template.IsDeleted, template.UpdatedUtc,
            company.Name, company.Observation, company.Status, company.DoNotContact, string.Join(",", company.Tags), company.IsDeleted, company.UpdatedUtc,
            person.Name, person.CompanyId, person.Status, person.DoNotContact, string.Join(",", person.Tags), person.IsDeleted, person.UpdatedUtc,
            deal.Title, deal.Value, deal.Stage, deal.WonUtc, deal.LostReason, deal.IsDeleted, deal.UpdatedUtc,
            activity.IsDeleted, activity.UpdatedUtc,
            task.Title, task.DueOn, task.CompletedUtc, task.IsDeleted, task.UpdatedUtc);
    });

    private sealed record Records(CompanyDto Company, PersonDto Person, DealDto Deal, ActivityDto Activity, TaskDto Task, MessageTemplateDto Template);
}

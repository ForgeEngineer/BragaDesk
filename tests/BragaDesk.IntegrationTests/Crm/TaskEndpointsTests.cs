using System.Net;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Tasks;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Crm;

public sealed class TaskEndpointsTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    [Fact]
    public async Task Create_rename_reschedule_complete_reopen_delete_happy_path()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var done = new DateTime(2026, 12, 21, 16, 30, 0, DateTimeKind.Utc);

        var task = await api.CreateTaskAsync("Renew business license");
        Assert.Null(task.CompanyId);
        Assert.Null(task.DueOn);

        var renamed = await api.SendOkAsync<TaskDto>(HttpMethod.Put, $"/api/v1/tasks/{task.Id}/title", new { title = "Renew license" });
        Assert.Equal("Renew license", renamed.Title);

        var snoozed = await api.SendOkAsync<TaskDto>(HttpMethod.Put, $"/api/v1/tasks/{task.Id}/due-on", new { dueOn = new DateOnly(2027, 1, 5) });
        Assert.Equal(new DateOnly(2027, 1, 5), snoozed.DueOn);

        try
        {
            factory.Clock.Set(done);
            var completed = await api.SendOkAsync<TaskDto>(HttpMethod.Post, $"/api/v1/tasks/{task.Id}/complete");
            Assert.True(completed.IsCompleted);
            Assert.Equal(done, completed.CompletedUtc);
        }
        finally
        {
            factory.Clock.Reset();
        }

        var refused = await api.SendAsync(HttpMethod.Put, $"/api/v1/tasks/{task.Id}/due-on", new { dueOn = new DateOnly(2027, 2, 1) });
        await ProblemAsync(refused, HttpStatusCode.Conflict, "task_completed");

        var reopened = await api.SendOkAsync<TaskDto>(HttpMethod.Post, $"/api/v1/tasks/{task.Id}/reopen");
        Assert.False(reopened.IsCompleted);
        var cleared = await api.SendOkAsync<TaskDto>(HttpMethod.Put, $"/api/v1/tasks/{task.Id}/due-on", new { dueOn = (DateOnly?)null });
        Assert.Null(cleared.DueOn);

        Assert.Equal(HttpStatusCode.NoContent, (await api.SendAsync(HttpMethod.Delete, $"/api/v1/tasks/{task.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await api.Http.GetAsync($"/api/v1/tasks/{task.Id}")).StatusCode);

        var blank = await api.Http.PostAsJsonAsync("/api/v1/tasks", new { title = "" });
        await ProblemAsync(blank, HttpStatusCode.UnprocessableEntity, "validation_failed");
    }

    [Fact]
    public async Task List_sorts_by_due_date_with_undated_last_and_filters()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();
        var undated = await api.CreateTaskAsync("Undated");
        await api.CreateTaskAsync("Later", new DateOnly(2027, 2, 1), companyId: company.Id);
        await api.CreateTaskAsync("Sooner", new DateOnly(2027, 1, 1));
        var done = await api.CreateTaskAsync("Done", new DateOnly(2027, 1, 15));
        await api.SendOkAsync<TaskDto>(HttpMethod.Post, $"/api/v1/tasks/{done.Id}/complete");

        Assert.Equal(["Sooner", "Done", "Later", "Undated"], await TitlesAsync(api, ""));
        Assert.Equal(["Later", "Done", "Sooner", "Undated"], await TitlesAsync(api, "?sortDescending=true"));
        Assert.Equal(["Sooner", "Later", "Undated"], await TitlesAsync(api, "?done=false"));
        Assert.Equal(["Done"], await TitlesAsync(api, "?done=true"));
        Assert.Equal(["Done", "Later"], await TitlesAsync(api, "?dueFrom=2027-01-02&dueTo=2027-02-01"));
        Assert.Equal(["Later"], await TitlesAsync(api, $"?companyId={company.Id}"));

        var page = await api.GetAsync<PagedResult<TaskDto>>("/api/v1/tasks?pageSize=3&page=2");
        Assert.Equal(4, page.TotalCount);
        Assert.Equal([undated.Id], page.Items.Select(t => t.Id));

        var backwards = await api.Http.GetAsync("/api/v1/tasks?dueFrom=2027-02-01&dueTo=2027-01-01");
        await ProblemAsync(backwards, HttpStatusCode.UnprocessableEntity, "validation_failed");
    }

    [Fact]
    public async Task Overdue_uses_the_accounts_time_zone_near_midnight()
    {
        var api = await CrmApi.SignUpAsync(factory); // America/New_York by default (EDT, UTC-4, in March 2026)
        await api.CreateTaskAsync("Due Mar 8", new DateOnly(2026, 3, 8));
        await api.CreateTaskAsync("Due Mar 9", new DateOnly(2026, 3, 9));
        await api.CreateTaskAsync("Undated");
        var done = await api.CreateTaskAsync("Done, due Mar 1", new DateOnly(2026, 3, 1));
        await api.SendOkAsync<TaskDto>(HttpMethod.Post, $"/api/v1/tasks/{done.Id}/complete");

        try
        {
            // 03:30 UTC on Mar 10 is still 23:30 on Mar 9 in New York: Mar 9 is due today, not overdue.
            factory.Clock.Set(new DateTime(2026, 3, 10, 3, 30, 0, DateTimeKind.Utc));
            Assert.Equal(["Due Mar 8"], await TitlesAsync(api, "?overdue=true"));

            // 04:30 UTC is 00:30 on Mar 10 in New York: now Mar 9 is overdue too.
            factory.Clock.Set(new DateTime(2026, 3, 10, 4, 30, 0, DateTimeKind.Utc));
            Assert.Equal(["Due Mar 8", "Due Mar 9"], await TitlesAsync(api, "?overdue=true"));

            // Same instant, account moved to Honolulu (UTC-10): it is 18:30 on Mar 9 there.
            await api.SendOkAsync<object>(HttpMethod.Put, "/api/v1/account/settings", new
            {
                timeZoneId = "Pacific/Honolulu", followUpCadenceDays = 7, followUpMaxAttempts = 3, staleDealDays = 14,
            });
            Assert.Equal(["Due Mar 8"], await TitlesAsync(api, "?overdue=true"));
        }
        finally
        {
            factory.Clock.Reset();
        }
    }

    private static async Task<IReadOnlyList<string>> TitlesAsync(CrmApi api, string query) =>
        (await api.GetAsync<PagedResult<TaskDto>>($"/api/v1/tasks{query}")).Items.Select(t => t.Title).ToList();
}

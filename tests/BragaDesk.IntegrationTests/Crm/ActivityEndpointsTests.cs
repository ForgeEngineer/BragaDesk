using System.Net;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Domain.Enums;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Crm;

public sealed class ActivityEndpointsTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    [Fact]
    public async Task Log_list_and_delete_happy_path()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();
        var now = new DateTime(2026, 12, 21, 14, 0, 0, DateTimeKind.Utc);

        ActivityDto defaulted;
        try
        {
            factory.Clock.Set(now);
            defaulted = await api.LogAsync(ActivityType.Call, ActivityDirection.Outbound, "Called, left voicemail", companyId: company.Id);
        }
        finally
        {
            factory.Clock.Reset();
        }

        Assert.Equal(now, defaulted.OccurredUtc);
        Assert.Equal(ActivityDirection.Outbound, defaulted.Direction);

        // An offset is converted to UTC.
        var withOffset = await api.PostAsync<ActivityDto>("/api/v1/activities", new
        {
            type = ActivityType.Meeting, direction = ActivityDirection.Inbound, summary = "They came by",
            companyId = company.Id, occurredUtc = "2026-12-20T09:00:00-05:00",
        });
        Assert.Equal(new DateTime(2026, 12, 20, 14, 0, 0, DateTimeKind.Utc), withOffset.OccurredUtc);

        var note = await api.LogAsync(ActivityType.Note, ActivityDirection.Internal, "Prefers mornings", companyId: company.Id, occurredUtc: now.AddDays(-5));

        var all = await api.GetAsync<PagedResult<ActivityDto>>("/api/v1/activities");
        Assert.Equal([defaulted.Id, withOffset.Id, note.Id], all.Items.Select(a => a.Id));

        Assert.Equal(HttpStatusCode.NoContent, (await api.SendAsync(HttpMethod.Delete, $"/api/v1/activities/{note.Id}")).StatusCode);
        Assert.Equal(2, (await api.GetAsync<PagedResult<ActivityDto>>("/api/v1/activities")).TotalCount);
    }

    [Fact]
    public async Task List_filters_by_link_type_and_date_range()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();
        var person = await api.CreatePersonAsync("Mike");
        var deal = await api.CreateDealAsync("Deal", personId: person.Id);
        var t0 = new DateTime(2026, 11, 1, 12, 0, 0, DateTimeKind.Utc);

        await api.LogAsync(ActivityType.Call, summary: "a", companyId: company.Id, occurredUtc: t0);
        await api.LogAsync(ActivityType.Email, summary: "b", personId: person.Id, occurredUtc: t0.AddDays(1));
        await api.LogAsync(ActivityType.Email, summary: "c", dealId: deal.Id, occurredUtc: t0.AddDays(2));

        Assert.Equal(["a"], await SummariesAsync(api, $"?companyId={company.Id}"));
        Assert.Equal(["b"], await SummariesAsync(api, $"?personId={person.Id}"));
        Assert.Equal(["c"], await SummariesAsync(api, $"?dealId={deal.Id}"));
        Assert.Equal(["c", "b"], await SummariesAsync(api, $"?type={(int)ActivityType.Email}"));
        Assert.Equal(["b"], await SummariesAsync(api, "?from=2026-11-02T12:00:00Z&to=2026-11-03T12:00:00Z"));

        var backwards = await api.Http.GetAsync("/api/v1/activities?from=2026-11-03T00:00:00Z&to=2026-11-02T00:00:00Z");
        await ProblemAsync(backwards, HttpStatusCode.UnprocessableEntity, "validation_failed");
    }

    [Fact]
    public async Task Outbound_to_an_effectively_do_not_contact_target_is_409_and_inbound_or_internal_is_allowed()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var dncCompany = await api.CreateCompanyAsync("Stop Calling Inc", new { doNotContact = true });
        var personOfDncCompany = await api.CreatePersonAsync("Employee", dncCompany.Id);
        var dncPerson = await api.CreatePersonAsync("Solo", extra: new { doNotContact = true });
        var dealOfDncPerson = await api.CreateDealAsync("Their deal", personId: dncPerson.Id);
        var fine = await api.CreateCompanyAsync("Fine Co");

        foreach (var target in new object[]
                 {
                     new { companyId = (Guid?)dncCompany.Id },
                     new { personId = (Guid?)personOfDncCompany.Id },
                     new { personId = (Guid?)dncPerson.Id },
                     new { dealId = (Guid?)dealOfDncPerson.Id },
                     new { companyId = (Guid?)fine.Id, personId = (Guid?)dncPerson.Id },
                 })
        {
            var body = Merge(new { type = ActivityType.Email, direction = ActivityDirection.Outbound, summary = "Following up" }, target);
            var response = await api.Http.PostAsJsonAsync("/api/v1/activities", body);
            await ProblemAsync(response, HttpStatusCode.Conflict, "do_not_contact");
        }

        Assert.Equal(0, (await api.GetAsync<PagedResult<ActivityDto>>("/api/v1/activities")).TotalCount);

        await api.LogAsync(ActivityType.Email, ActivityDirection.Inbound, "They wrote to us", personId: personOfDncCompany.Id);
        await api.LogAsync(ActivityType.Note, ActivityDirection.Internal, "Do not call", companyId: dncCompany.Id);
        await api.LogAsync(ActivityType.Call, ActivityDirection.Outbound, "Fine", companyId: fine.Id);
        Assert.Equal(3, (await api.GetAsync<PagedResult<ActivityDto>>("/api/v1/activities")).TotalCount);
    }

    [Fact]
    public async Task Invalid_input_returns_422()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync();

        var outboundNote = await api.Http.PostAsJsonAsync("/api/v1/activities", new
        {
            type = ActivityType.Note, direction = ActivityDirection.Outbound, summary = "x", companyId = company.Id,
        });
        var problem = await ProblemAsync(outboundNote, HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("direction", out _));

        var internalCall = await api.Http.PostAsJsonAsync("/api/v1/activities", new
        {
            type = ActivityType.Call, direction = ActivityDirection.Internal, summary = "x", companyId = company.Id,
        });
        await ProblemAsync(internalCall, HttpStatusCode.UnprocessableEntity, "validation_failed");

        var noLink = await api.Http.PostAsJsonAsync("/api/v1/activities", new { type = ActivityType.Call, direction = ActivityDirection.Outbound, summary = "x" });
        await ProblemAsync(noLink, HttpStatusCode.UnprocessableEntity, "validation_failed");

        var missingType = await api.Http.PostAsJsonAsync("/api/v1/activities", new { summary = "x", companyId = company.Id });
        problem = await ProblemAsync(missingType, HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.True(problem.GetProperty("errors").TryGetProperty("type", out _));

        var tooLong = await api.Http.PostAsJsonAsync("/api/v1/activities", new
        {
            type = ActivityType.Call, direction = ActivityDirection.Outbound, summary = new string('x', 4001), companyId = company.Id,
        });
        await ProblemAsync(tooLong, HttpStatusCode.UnprocessableEntity, "validation_failed");
    }

    private static Dictionary<string, object?> Merge(object first, object second) =>
        new[] { first, second }
            .SelectMany(o => o.GetType().GetProperties().Select(p => (p.Name, Value: p.GetValue(o))))
            .ToDictionary(p => p.Name, p => p.Value);

    private static async Task<IReadOnlyList<string>> SummariesAsync(CrmApi api, string query) =>
        (await api.GetAsync<PagedResult<ActivityDto>>($"/api/v1/activities{query}")).Items.Select(a => a.Summary).ToList();
}

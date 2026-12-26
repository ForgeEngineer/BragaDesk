using System.Net;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using BragaDesk.Infrastructure.Persistence.Migrations;
using BragaDesk.IntegrationTests.Import;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Crm;

/// <summary>What the Activity screen needs from GET /activities.</summary>
public sealed class ActivityScreenTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    private const string Url = "/api/v1/activities";

    [Fact]
    public async Task Import_notes_can_be_hidden_and_a_note_someone_wrote_is_not_one()
    {
        var api = await CrmApi.SignUpAsync(factory);
        await api.ImportAsync(ImportFiles.Seed("maple-county-prospects.xlsx"));
        var company = await api.CreateCompanyAsync();
        await api.LogAsync(ActivityType.Note, ActivityDirection.Internal, "Mine", company.Id);

        var all = await ListAsync(api, "pageSize=100");
        Assert.True(all.TotalCount > 1);
        Assert.Equal(all.TotalCount - 1, (await ListAsync(api, "imported=true")).TotalCount);
        var mine = Assert.Single((await ListAsync(api, "imported=false")).Items);
        Assert.Equal(("Mine", false), (mine.Summary, mine.IsImported));
        Assert.All(all.Items.Where(a => a.Summary != "Mine"), a => Assert.True(a.IsImported));
    }

    [Fact]
    public async Task The_migration_marks_only_the_notes_an_import_wrote()
    {
        var api = await CrmApi.SignUpAsync(factory);
        await api.ImportAsync(ImportFiles.Seed("maple-county-prospects.xlsx"));
        var notes = (await ListAsync(api, "imported=true")).TotalCount;
        var imported = (await ListAsync(api, "")).Items[0].CompanyId!.Value;
        await api.LogAsync(ActivityType.Note, ActivityDirection.Internal, "Mine", imported);
        await api.LogAsync(companyId: imported);

        // As it was before the column existed, then what the migration runs.
        await factory.QueryDbAsync(db => db.Activities.IgnoreQueryFilters().Where(a => a.AccountId == api.AccountId)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.IsImported, false)));
        Assert.Equal(0, (await ListAsync(api, "imported=true")).TotalCount);
        await factory.QueryDbAsync(db => db.Database.ExecuteSqlRawAsync(AddActivityIsImported.Backfill));

        Assert.Equal(notes, (await ListAsync(api, "imported=true")).TotalCount);
        Assert.Equal(2, (await ListAsync(api, "imported=false")).TotalCount);
    }

    [Fact]
    public async Task Entries_carry_the_names_of_their_links_until_the_record_is_deleted()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var company = await api.CreateCompanyAsync("Acme");
        var person = await api.CreatePersonAsync("Ana", company.Id);
        var deal = await api.CreateDealAsync("Roof", company.Id);
        var logged = await api.LogAsync(companyId: company.Id, personId: person.Id, dealId: deal.Id);

        Assert.Equal(("Acme", "Ana", "Roof"), (logged.CompanyName, logged.PersonName, logged.DealTitle));
        Assert.Equal(logged, (await ListAsync(api, "")).Items.Single());
        Assert.Equal(logged, (await api.GetAsync<PagedResult<ActivityDto>>($"/api/v1/companies/{company.Id}/timeline")).Items.Single());

        await api.SendAsync(HttpMethod.Delete, $"/api/v1/deals/{deal.Id}");
        var after = (await ListAsync(api, "")).Items.Single();
        Assert.Equal((deal.Id, null), (after.DealId, after.DealTitle));
    }

    [Fact]
    public async Task Direction_and_days_of_the_accounts_calendar_filter_the_list()
    {
        var api = await CrmApi.SignUpAsync(factory); // America/New_York: UTC-5 in December
        var company = await api.CreateCompanyAsync();
        Task LogAsync(string summary, ActivityDirection direction, int day, int hour, int minute) => api.LogAsync(
            ActivityType.Email, direction, summary, company.Id, occurredUtc: new DateTime(2026, 12, day, hour, minute, 0, DateTimeKind.Utc));
        await LogAsync("late on the 9th", ActivityDirection.Outbound, 10, 4, 59);
        await LogAsync("first on the 10th", ActivityDirection.Inbound, 10, 5, 0);
        await LogAsync("last on the 11th", ActivityDirection.Outbound, 12, 4, 59);
        await LogAsync("first on the 12th", ActivityDirection.Inbound, 12, 5, 0);

        async Task<IEnumerable<string>> SummariesAsync(string query) => (await ListAsync(api, query)).Items.Select(a => a.Summary);
        Assert.Equal(["last on the 11th", "first on the 10th"], await SummariesAsync("fromDate=2026-12-10&toDate=2026-12-11"));
        Assert.Equal(["first on the 10th"], await SummariesAsync("fromDate=2026-12-10&toDate=2026-12-10"));
        Assert.Equal(["first on the 12th"], await SummariesAsync("fromDate=2026-12-12"));
        Assert.Equal(["late on the 9th"], await SummariesAsync("toDate=2026-12-09"));
        Assert.Equal(["first on the 12th", "first on the 10th"], await SummariesAsync("direction=2"));
        Assert.Equal(["last on the 11th"], await SummariesAsync("fromDate=2026-12-10&toDate=2026-12-11&from=2026-12-11T00:00:00Z"));

        foreach (var bad in new[] { "fromDate=2026-12-11&toDate=2026-12-10", "direction=9", "fromDate=nonsense" })
        {
            await ProblemAsync(await api.Http.GetAsync($"{Url}?{bad}"), HttpStatusCode.UnprocessableEntity, "validation_failed");
        }
    }

    private static Task<PagedResult<ActivityDto>> ListAsync(CrmApi api, string query) =>
        api.GetAsync<PagedResult<ActivityDto>>($"{Url}?{query}");
}

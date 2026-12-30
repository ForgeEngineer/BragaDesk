using System.Net;
using System.Text;
using System.Text.Json;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.AccountSettings;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.People;
using BragaDesk.Application.Features.Templates;
using BragaDesk.Domain.Enums;
using BragaDesk.IntegrationTests.Import;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;

namespace BragaDesk.IntegrationTests.Crm;

/// <summary>ZIP codes, "Where you start from" and the order "Nearest first".</summary>
public sealed class NearestFirstTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    private const string Start = "Charlotte, NC";

    [Fact]
    public async Task The_nearest_companies_come_first_on_every_page_and_those_without_a_place_last_by_name()
    {
        var api = await ReadyAsync();
        await FillAsync(api);

        var all = await CompaniesAsync(api, "sortBy=nearest");
        Assert.Equal(["Here", "Gastonia Co", "By ZIP", "Raleigh Co", "Boston Co", "A nowhere", "B no state", "C typing mistake"], all.Items.Select(c => c.Name));
        Assert.Equal((8, 3), (all.TotalCount, all.WithoutDistance));
        Assert.Equal(0, all.Items[0].DistanceMiles);
        Assert.InRange(all.Items[1].DistanceMiles!.Value, 15, 25);
        Assert.InRange(all.Items[4].DistanceMiles!.Value, 715, 730);
        Assert.All(all.Items.TakeLast(3), c => Assert.Null(c.DistanceMiles));

        var paged = new List<string>();
        for (var page = 1; page <= 4; page++)
        {
            var one = await CompaniesAsync(api, $"sortBy=nearest&pageSize=3&page={page}");
            Assert.Equal((8, 3), (one.TotalCount, one.WithoutDistance));
            paged.AddRange(one.Items.Select(c => c.Name));
        }

        Assert.Equal(all.Items.Select(c => c.Name), paged);

        // The distance is there in every order and on the company's own page, and is the same.
        var byName = await CompaniesAsync(api, "sortBy=name");
        Assert.Null(byName.WithoutDistance);
        foreach (var company in byName.Items)
        {
            Assert.Equal(all.Items.Single(c => c.Id == company.Id).DistanceMiles, company.DistanceMiles);
            Assert.Equal(company.DistanceMiles, (await api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{company.Id}")).Company.DistanceMiles);
        }
    }

    [Fact]
    public async Task It_works_with_the_search_and_every_filter()
    {
        var api = await ReadyAsync();
        await FillAsync(api);

        async Task<string[]> NamesAsync(string filter) => (await CompaniesAsync(api, $"sortBy=nearest&{filter}")).Items.Select(c => c.Name).ToArray();
        Assert.Equal(["Gastonia Co", "Raleigh Co", "Boston Co"], await NamesAsync("search=co"));
        Assert.Equal(["Gastonia Co", "Boston Co", "A nowhere"], await NamesAsync("tag=far"));
        Assert.Equal(["Raleigh Co"], await NamesAsync("status=2"));
        Assert.Equal(["Here"], await NamesAsync("reachable=true"));
        Assert.Equal(["Here", "Gastonia Co", "By ZIP", "Raleigh Co", "Boston Co", "A nowhere", "B no state", "C typing mistake"], await NamesAsync("view=neverContacted"));
        Assert.Equal(["Raleigh Co"], await NamesAsync("view=customers"));
        Assert.Empty(await NamesAsync("view=activeDeal"));
        Assert.Equal(0, (await CompaniesAsync(api, "sortBy=nearest&view=activeDeal")).WithoutDistance);

        // "Show them": only those without a place, also in the counts and the tags, and without a starting place too.
        Assert.Equal(["A nowhere", "B no state", "C typing mistake"], await NamesAsync("withoutPlace=true"));
        Assert.Equal(["A nowhere"], await NamesAsync("withoutPlace=true&tag=far"));
        Assert.Equal(5, (await NamesAsync("withoutPlace=false")).Length);
        Assert.Equal((3, 3, 0), Counts(await api.GetAsync<CompanyViewCounts>("/api/v1/companies/view-counts?withoutPlace=true")));
        Assert.Equal(1, Assert.Single((await api.GetAsync<List<JsonElement>>("/api/v1/companies/tags?withoutPlace=true"))).GetProperty("count").GetInt32());
        await CaptureEndpointsTests.SettingsAsync(api, new { startingPlace = "" });
        Assert.Equal(["A nowhere", "B no state", "C typing mistake"], await NamesAsync("withoutPlace=true"));

        static (int, int, int) Counts(CompanyViewCounts c) => (c.All, c.NeverContacted, c.Customers);
    }

    [Fact]
    public async Task People_come_in_the_order_of_their_companies()
    {
        var api = await ReadyAsync();
        var (far, near) = (await PlacedAsync(api, "Far", "Raleigh", "NC"), await PlacedAsync(api, "Near", "Gastonia", "NC"));
        var nowhere = await PlacedAsync(api, "Nowhere", null, null);
        foreach (var (name, company) in new (string, Guid?)[] { ("Ana", far.Id), ("Zoe", near.Id), ("Bo", near.Id), ("Cy", nowhere.Id), ("Al", null) })
        {
            await api.CreatePersonAsync(name, company);
        }

        var people = await api.GetAsync<PagedResult<PersonDto>>("/api/v1/people?sortBy=nearest");
        Assert.Equal(["Bo", "Zoe", "Ana", "Al", "Cy"], people.Items.Select(p => p.Name));
        Assert.Equal((5, 2), (people.TotalCount, people.WithoutDistance));
        Assert.Equal([near.DistanceMiles, near.DistanceMiles, far.DistanceMiles, null, null], people.Items.Select(p => p.DistanceMiles));
        Assert.Equal(["Ana", "Al"], (await api.GetAsync<PagedResult<PersonDto>>("/api/v1/people?sortBy=nearest&search=a&pageSize=2&page=2")).Items.Select(p => p.Name));
        Assert.Equal(["Al", "Cy"], (await api.GetAsync<PagedResult<PersonDto>>("/api/v1/people?withoutPlace=true")).Items.Select(p => p.Name));
        foreach (var person in people.Items)
        {
            Assert.Equal(person.DistanceMiles, (await api.GetAsync<PersonDto>($"/api/v1/people/{person.Id}")).DistanceMiles);
        }

        // A deleted company is no company: its person has no distance any more.
        await factory.QueryDbAsync(db => db.Companies.IgnoreQueryFilters().Where(c => c.Id == far.Id).ExecuteUpdateAsync(set => set.SetProperty(c => c.IsDeleted, true)));
        people = await api.GetAsync<PagedResult<PersonDto>>("/api/v1/people?sortBy=nearest");
        Assert.Equal(["Bo", "Zoe", "Al", "Ana", "Cy"], people.Items.Select(p => p.Name));
    }

    [Fact]
    public async Task Another_starting_place_city_or_ZIP_code_changes_the_distances_at_once()
    {
        var api = await ReadyAsync();
        var acme = await PlacedAsync(api, "Acme", "Raleigh", "NC");
        Assert.InRange(acme.DistanceMiles!.Value, 125, 135);

        await CaptureEndpointsTests.SettingsAsync(api, new { startingPlace = "02134" });
        Assert.InRange((await ReadAsync()).DistanceMiles!.Value, 600, 625);

        await PutAsync(new { name = "Acme", city = "Boston", state = "MA", source = 7 });
        Assert.InRange((await ReadAsync()).DistanceMiles!.Value, 1, 10);

        var moved = await PutAsync(new { name = "Acme", city = "Boston", state = "MA", zipCode = "282021234", source = 7 });
        Assert.Equal("28202-1234", moved.ZipCode);
        Assert.InRange(moved.DistanceMiles!.Value, 710, 735);
        Assert.Equal(moved.DistanceMiles, (await ReadAsync()).DistanceMiles);

        // Without a starting place there are no distances, and the order is the one by name.
        await CaptureEndpointsTests.SettingsAsync(api, new { startingPlace = " " });
        await PlacedAsync(api, "Aaa", "Seattle", "WA");
        var list = await CompaniesAsync(api, "sortBy=nearest");
        Assert.Equal(["Aaa", "Acme"], list.Items.Select(c => c.Name));
        Assert.All(list.Items, c => Assert.Null(c.DistanceMiles));
        Assert.Null(list.WithoutDistance);

        Task<CompanyDto> PutAsync(object body) => api.SendOkAsync<CompanyDto>(HttpMethod.Put, $"/api/v1/companies/{acme.Id}", body);
        async Task<CompanyDto> ReadAsync() => (await api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{acme.Id}")).Company;
    }

    [Fact]
    public async Task The_starting_place_is_checked_kept_when_absent_and_cleared_when_empty()
    {
        var api = await CrmApi.SignUpAsync(factory);
        async Task<(string?, bool)> SavedAsync()
        {
            var settings = await api.GetAsync<AccountSettingsDto>("/api/v1/account/settings");
            return (settings.StartingPlace, settings.NewContactsNearestFirst);
        }

        Assert.Equal((null, false), await SavedAsync());
        await CaptureEndpointsTests.SettingsAsync(api, new { startingPlace = "  Charlotte,   NC ", newContactsNearestFirst = true });
        Assert.Equal((Start, true), await SavedAsync());
        await CaptureEndpointsTests.SettingsAsync(api, new { });
        Assert.Equal((Start, true), await SavedAsync());

        foreach (var (bad, says) in new[] { ("Anytown, NC", "can't find"), ("00000", "can't find"), ("Fairview, NC", "more than one"), ("Charlotte", "city and state"), (new string('x', 201), "200") })
        {
            var refused = await api.SendAsync(HttpMethod.Put, "/api/v1/account/settings", new
            {
                accountName = "Must not change", timeZoneId = "America/New_York", followUpCadenceDays = 9, followUpMaxAttempts = 3, staleDealDays = 14, startingPlace = bad,
            });
            var problem = await ProblemAsync(refused, HttpStatusCode.UnprocessableEntity, "validation_failed");
            Assert.Contains(says, problem.GetProperty("errors").GetProperty("startingPlace")[0].GetString());
        }

        var after = await api.GetAsync<AccountSettingsDto>("/api/v1/account/settings");
        Assert.Equal((Start, "Test Co", 7), (after.StartingPlace, after.AccountName, after.FollowUpCadenceDays));
        await CaptureEndpointsTests.SettingsAsync(api, new { startingPlace = "", newContactsNearestFirst = false });
        Assert.Equal((null, false), await SavedAsync());
    }

    [Fact]
    public async Task An_import_fills_the_ZIP_code_with_its_zeros_and_changes_no_company_that_was_there()
    {
        var api = await ReadyAsync();
        await api.CreateCompanyAsync("Old Co", new { city = "Raleigh", state = "NC" });

        await api.ImportAsync(new TestFile("list.csv", Encoding.UTF8.GetBytes("Company,ZIP,Why contact\nOld Co,02134,x\nText Co,02134-1234,\nExcel Co,2134,Sells bread\n")));
        await api.ImportAsync(ImportFiles.Xlsx(["Company", "ZIP Code"], ["Number Co", 2134d], ["Long Co", 21341234d]));

        var byName = (await CompaniesAsync(api, "")).Items.ToDictionary(c => c.Name);
        Assert.Equal((null, "Raleigh"), (byName["Old Co"].ZipCode, byName["Old Co"].City));
        Assert.Equal(
            ["02134-1234", "02134", "02134", "02134-1234"], new[] { "Text Co", "Excel Co", "Number Co", "Long Co" }.Select(n => byName[n].ZipCode));
        Assert.InRange(byName["Excel Co"].DistanceMiles!.Value, 710, 735);
        var notes = await api.GetAsync<PagedResult<ActivityDto>>("/api/v1/activities");
        Assert.Equal("Why contact: Sells bread", Assert.Single(notes.Items).Summary);
    }

    [Fact]
    public async Task What_happened_keeps_the_ZIP_code_of_the_company_it_changes()
    {
        var api = await ReadyAsync();
        var acme = await api.CreateCompanyAsync("Acme", new { zipCode = "02134" });
        await api.SendOkAsync<JsonElement>(HttpMethod.Post, "/api/v1/capture/confirm", new { contact = new { companyId = acme.Id }, phone = "704-555-0147" });
        var after = (await api.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{acme.Id}")).Company;
        Assert.Equal(("704-555-0147", "02134"), (after.Phone, after.ZipCode));
    }

    [Fact]
    public async Task New_people_on_Today_can_start_with_the_nearest_and_nothing_else_moves()
    {
        var api = await ReadyAsync();
        await api.CreateCompanyAsync("A nowhere", new { phone = "704-555-0101" });
        await api.CreateCompanyAsync("B Boston", new { phone = "704-555-0102", city = "Boston", state = "MA", tags = new[] { "far" } });
        await PlacedAsync(api, "C Raleigh", "Raleigh", "NC");
        await PlacedAsync(api, "D Gastonia", "Gastonia", "NC");
        foreach (var (name, city) in new[] { ("Z overdue", "Boston"), ("Y overdue", "Gastonia") })
        {
            var company = await api.CreateCompanyAsync(name, new { city, state = city == "Boston" ? "MA" : "NC" });
            await api.CreateTaskAsync("Call", new DateOnly(2020, 1, name[0] == 'Z' ? 1 : 2), company.Id);
        }

        var (items, contacts) = await TodayAsync();
        Assert.Equal(["Z overdue", "Y overdue"], items);
        Assert.Equal(["A nowhere", "B Boston", "C Raleigh", "D Gastonia"], contacts);

        await CaptureEndpointsTests.SettingsAsync(api, new { newContactsNearestFirst = true });
        Assert.Equal(["D Gastonia", "C Raleigh", "B Boston", "A nowhere"], (await TodayAsync()).Contacts);
        Assert.Equal(items, (await TodayAsync()).Items);

        // The daily number is the nearest of all, not the best ones in another order; focus tags still count.
        await CaptureEndpointsTests.SettingsAsync(api, new { dailyNewContacts = 2 });
        Assert.Equal(["D Gastonia", "C Raleigh"], (await TodayAsync()).Contacts);
        await CaptureEndpointsTests.SettingsAsync(api, new { focusTags = new[] { "far" } });
        Assert.Equal(["B Boston"], (await TodayAsync()).Contacts);

        // Without a starting place it is as before.
        await CaptureEndpointsTests.SettingsAsync(api, new { focusTags = Array.Empty<string>(), dailyNewContacts = 5, startingPlace = "" });
        Assert.Equal(contacts, (await TodayAsync()).Contacts);

        async Task<(string[] Items, string[] Contacts)> TodayAsync()
        {
            var today = await api.GetAsync<JsonElement>("/api/v1/today");
            return (today.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("name").GetString()!).ToArray(),
                today.GetProperty("newContacts").GetProperty("companies").EnumerateArray().Select(c => c.GetProperty("name").GetString()!).ToArray());
        }
    }

    [Fact]
    public async Task Another_account_neither_sees_nor_changes_any_of_it()
    {
        var (mine, theirs) = (await ReadyAsync(), await ReadyAsync());
        var secret = await theirs.CreateCompanyAsync("Theirs", new { city = "Gastonia", state = "NC", zipCode = "28052" });
        await PlacedAsync(mine, "Mine", null, null);

        var list = await CompaniesAsync(mine, "sortBy=nearest");
        Assert.Equal(("Mine", 1, 1), (Assert.Single(list.Items).Name, list.TotalCount, list.WithoutDistance));
        await ProblemAsync(await mine.SendAsync(HttpMethod.Put, $"/api/v1/companies/{secret.Id}", new { name = "X", zipCode = "02134", source = 7 }), HttpStatusCode.NotFound, "not_found");
        await CaptureEndpointsTests.SettingsAsync(mine, new { startingPlace = "02134", newContactsNearestFirst = true });

        Assert.Equal(("28052", secret.DistanceMiles), Of((await theirs.GetAsync<CompanyDetailsDto>($"/api/v1/companies/{secret.Id}")).Company));
        var settings = await theirs.GetAsync<AccountSettingsDto>("/api/v1/account/settings");
        Assert.Equal((Start, false), (settings.StartingPlace, settings.NewContactsNearestFirst));

        // Somebody who hasn't said where they start from doesn't start from where others do.
        var third = await ReadyAsync();
        await CaptureEndpointsTests.SettingsAsync(third, new { startingPlace = "" });
        await PlacedAsync(third, "Third", "Gastonia", "NC");
        var alone = await CompaniesAsync(third, "sortBy=nearest");
        Assert.Null(Assert.Single(alone.Items).DistanceMiles);
        Assert.Null(alone.WithoutDistance);

        static (string?, int?) Of(CompanyDto c) => (c.ZipCode, c.DistanceMiles);
    }

    [Fact]
    public async Task The_AI_is_never_told_a_ZIP_code_a_distance_or_the_starting_place()
    {
        var api = await CaptureEndpointsTests.SignUpWithAiAsync(factory, new { startingPlace = "Spokane, WA", newContactsNearestFirst = true });
        var acme = await api.CreateCompanyAsync("Acme", new { city = "Raleigh", state = "NC", zipCode = "27601-1459" });
        var mike = await api.CreatePersonAsync("Mike", acme.Id);
        await api.LogAsync(companyId: acme.Id, personId: mike.Id);
        var template = await api.PostAsync<MessageTemplateDto>("/api/v1/templates", new { name = "Hi", channel = 1, subject = "Hello", body = "Hi {FirstName}" });

        factory.Ai.Script(CaptureEndpointsTests.Answer());
        await api.SendOkAsync<JsonElement>(HttpMethod.Post, "/api/v1/capture/propose", new { text = "Talked to Mike at Acme, wants a roof repair for $4,800" });
        AssertSilent();
        factory.Ai.Script(JsonSerializer.Serialize(new { subject = "Hello", body = "Hi {FirstName}" }));
        await api.SendOkAsync<JsonElement>(HttpMethod.Post, $"/api/v1/templates/{template.Id}/draft", new { companyId = acme.Id, personId = mike.Id });
        AssertSilent();

        void AssertSilent()
        {
            var request = Assert.Single(factory.Ai.Calls).Request;
            Assert.NotNull(acme.DistanceMiles);
            foreach (var secret in new[] { "27601", "1459", "Spokane", "Raleigh", "miles", acme.DistanceMiles.ToString()! })
            {
                Assert.DoesNotContain(secret, request.Input + request.Instructions + request.Schema, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    // ---- Helpers -----------------------------------------------------------------------------------------------------

    private async Task<CrmApi> ReadyAsync()
    {
        var api = await CrmApi.SignUpAsync(factory);
        await CaptureEndpointsTests.SettingsAsync(api, new { startingPlace = Start });
        return api;
    }

    private static Task<CompanyDto> PlacedAsync(CrmApi api, string name, string? city, string? state) => api.CreateCompanyAsync(name, new { city, state });

    private static async Task FillAsync(CrmApi api)
    {
        await api.CreateCompanyAsync("Raleigh Co", new { city = "raleigh", state = "North Carolina", status = 2 });
        await api.CreateCompanyAsync("C typing mistake", new { city = "Ralegh", state = "NC" });
        await api.CreateCompanyAsync("Boston Co", new { city = "Boston", state = "MA", tags = new[] { "far" } });
        await api.CreateCompanyAsync("A nowhere", new { tags = new[] { "far" } });
        await api.CreateCompanyAsync("Gastonia Co", new { city = "Gastonia", state = "NC", tags = new[] { "far" } });
        await api.CreateCompanyAsync("B no state", new { city = "Charlotte" });
        await api.CreateCompanyAsync("Here", new { city = "CHARLOTTE", state = "nc", phone = "704-555-0100" });
        await api.CreateCompanyAsync("By ZIP", new { city = "Boston", state = "MA", zipCode = "27601" }); // in Raleigh, a little off its middle
    }

    private static Task<PagedResult<CompanyDto>> CompaniesAsync(CrmApi api, string query) => api.GetAsync<PagedResult<CompanyDto>>($"/api/v1/companies?{query}");
}

using System.Net;
using System.Text;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Import;
using BragaDesk.Application.Features.People;
using BragaDesk.Domain.Enums;
using BragaDesk.IntegrationTests.Crm;
using BragaDesk.IntegrationTests.Persistence;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;
using static BragaDesk.IntegrationTests.Import.ImportFiles;

namespace BragaDesk.IntegrationTests.Import;

/// <summary>/api/v1/import/companies through real HTTP on PostgreSQL.</summary>
public sealed class ImportEndpointsTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    private static readonly string[] Full =
    [
        "Company", "Segment", "Industry", "City", "State", "Website", "Phone", "Email", "Approx size", "Why contact",
        "Contact name", "Contact role", "Source URL", "Date added", "Person 1 Name", "Person 1 Title", "Person 1 LinkedIn URL",
        "Person 2 Name", "People confidence", "People source URLs",
    ];

    [Fact]
    public async Task Preview_reports_every_row_and_saves_nothing()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var file = Xlsx(["Company", "Email", "Person 1 Name"],
            ["Acme", null, "Ana Lima"], ["ACME ", null, null], [null, "a@b.example", null], ["Zenith", "not an email", null]);

        var report = await api.ReportAsync(await api.PreviewImportAsync(file));

        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(file.Content)), report.FileHash);
        Assert.Equal(new ImportTotals(1, 1, 1, 2), report.Totals);
        Assert.Equal(
            [
                (2, "Acme", ImportRowAction.Create, null), (3, "ACME", ImportRowAction.Skip, "duplicate_in_file"),
                (4, null, ImportRowAction.Error, "invalid_row"), (5, "Zenith", ImportRowAction.Error, "invalid_row"),
            ],
            report.Rows.Select(r => (r.Row, r.Company, r.Action, r.Reason)));
        Assert.Equal("Company is empty.", report.Rows[2].Message);

        Assert.Equal((0, 0, 0), await CountsAsync(api));
    }

    [Fact]
    public async Task Confirm_creates_companies_people_primary_contact_tags_and_note()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var file = Xlsx(Full,
            ["Acme Roofing", "2-East", "Roofing", "Mapleton", "NC", "https://www.acme.example/?gclid=" + new string('x', 300), 7045550111d,
             "office@acme.example", "11-25", "Met at the fair", "ana LIMA", "Owner", "https://directory.example/acme", new DateTime(2026, 12, 15),
             "Ana Lima", "Owner", "https://www.linkedin.com/in/sample-ana", "Bo Reyes", "High", "https://acme.example/about"],
            ["Bare Company"]);

        var report = await api.ImportAsync(file, " Juniper County ");

        Assert.Equal(new ImportTotals(2, 2, 0, 0), report.Totals);
        var companies = (await CompaniesAsync(api)).ToDictionary(c => c.Name);
        var acme = companies["Acme Roofing"];
        Assert.Equal(("https://www.acme.example/", "704-555-0111", "office@acme.example"), (acme.Website, acme.Phone, acme.Email));
        Assert.Equal(("Roofing", "Mapleton", "NC"), (acme.Industry, acme.City, acme.State));
        Assert.Equal((RelationshipStatus.Lead, Source.Import), (acme.Status, acme.Source));
        Assert.Equal(["east", "juniper county"], acme.Tags);
        Assert.Equal(["juniper county"], companies["Bare Company"].Tags);
        Assert.Null(companies["Bare Company"].PrimaryContact);

        var people = (await api.GetAsync<PagedResult<PersonDto>>($"/api/v1/people?companyId={acme.Id}")).Items;
        Assert.Equal([("Ana Lima", "Owner", true), ("Bo Reyes", null, false)], people.Select(p => (p.Name, p.Title, p.IsPrimaryContact)));
        Assert.All(people, p => Assert.Equal(["confidence-high"], p.Tags));
        Assert.Equal((people[0].Id, "Ana Lima", "Owner"), (acme.PrimaryContact!.Id, acme.PrimaryContact.Name, acme.PrimaryContact.Title));

        var note = Assert.Single((await api.GetAsync<PagedResult<ActivityDto>>("/api/v1/activities")).Items);
        Assert.Equal((ActivityType.Note, ActivityDirection.Internal, (Guid?)acme.Id), (note.Type, note.Direction, note.CompanyId));
        Assert.Equal(
            "Why contact: Met at the fair\nApprox size: 11-25\nSource URL: https://directory.example/acme\n"
            + "People source URLs: https://acme.example/about\nDate added: 2026-12-15",
            note.Summary);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_the_All_sheet_is_read_wherever_it_is(bool allFirst)
    {
        var api = await CrmApi.SignUpAsync(factory);
        var all = new Sheet("All", ["Company"], ["Acme"], ["Zenith"]);
        var segment = new Sheet("1-North", ["Company"], ["Acme"], ["Only In The Segment Sheet"]);

        var report = await api.ImportAsync(allFirst ? Xlsx(all, segment) : Xlsx(segment, all));

        Assert.Equal("All", report.Sheet);
        Assert.Equal(new ImportTotals(2, 0, 0, 0), report.Totals);
        Assert.Equal(["Acme", "Zenith"], (await CompaniesAsync(api)).Select(c => c.Name));
    }

    /// <summary>The groups of a file are the user's own words: none is special, as the name of a sheet or in Segment.</summary>
    [Fact]
    public async Task Any_group_name_is_accepted_as_a_sheet_and_as_a_tag()
    {
        (string Group, string Tag)[] groups =
            [("1-Lantern Row", "lantern row"), ("7. Moss & Pebble", "moss & pebble"), ("Otter Lane", "otter lane"), ("12 - Ünder the Bridge", "ünder the bridge")];
        object?[][] rows = [.. groups.Select((g, i) => new object?[] { $"Sample {i}", g.Group })];
        var file = Xlsx([new Sheet("All", ["Company", "Segment"], rows), .. groups.Select((g, i) => new Sheet(g.Group, ["Company", "Segment"], rows[i]))]);

        var whole = await CrmApi.SignUpAsync(factory);
        var report = await whole.ImportAsync(file);
        Assert.Equal(("All", new ImportTotals(4, 0, 0, 0)), (report.Sheet, report.Totals));
        Assert.Equal(groups.Select(g => g.Tag), (await CompaniesAsync(whole)).OrderBy(c => c.Name).Select(c => Assert.Single(c.Tags)));

        // One group on its own, chosen by the name of its sheet.
        foreach (var (group, i) in groups.Select((g, i) => (g.Group, i)))
        {
            var response = await whole.UploadAsync("preview", file, sheet: group);
            var chosen = await whole.ReportAsync(response);
            Assert.Equal((group, $"Sample {i}"), (chosen.Sheet, Assert.Single(chosen.Rows).Company));
        }
    }

    [Fact]
    public async Task Without_an_All_sheet_only_the_first_sheet_is_read()
    {
        var api = await CrmApi.SignUpAsync(factory);

        var report = await api.ImportAsync(Xlsx(new Sheet("Prospects", ["Company"], ["Acme"]), new Sheet("Old", ["Company"], ["Zenith"])));

        Assert.Equal(("Prospects", 1), (report.Sheet, report.Totals.Companies));
    }

    [Fact]
    public async Task Importing_the_same_file_twice_creates_nothing_the_second_time()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var file = Seed("cedar-county-prospects.xlsx");

        var first = await api.ImportAsync(file, "cedar county");
        var before = await CountsAsync(api);
        var second = await api.ImportAsync(file, "cedar county");

        Assert.Equal(new ImportTotals(7, 7, 0, 0), first.Totals);
        Assert.Equal(new ImportTotals(0, 0, 7, 0), second.Totals);
        Assert.All(second.Rows, r => Assert.Equal("already_exists", r.Reason));
        Assert.Equal(before, await CountsAsync(api));
    }

    [Fact]
    public async Task Two_confirms_of_one_file_at_the_same_time_create_its_companies_once()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var file = Seed("maple-county-prospects.xlsx");
        var hash = (await api.ReportAsync(await api.PreviewImportAsync(file))).FileHash;

        var reports = await Task.WhenAll(Enumerable.Range(0, 4).Select(async _ => await api.ReportAsync(await api.ConfirmImportAsync(file, hash))));

        Assert.Equal([0, 0, 0, 6], reports.Select(r => r.Totals.Companies).Order());
        Assert.Equal(6, (await CountsAsync(api)).Companies);
    }

    [Fact]
    public async Task Duplicates_by_website_name_and_across_files_are_skipped_and_existing_data_is_untouched()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var acme = await api.CreateCompanyAsync("Acme", new { website = "HTTP://acme.example/", city = "Mapleton" });

        var first = await api.ImportAsync(Xlsx(["Company", "Website", "City", "Person 1 Name"],
            ["Acme Renamed", "https://www.acme.example?utm=1", "Pinefield", "Ana"],
            [" acme ", null, "Pinefield", "Ana"],
            ["Zenith", "https://zenith.example", null, null],
            ["Zenith Again", "www.zenith.example/", null, null]));
        var second = await api.ImportAsync(Xlsx(["Company", "Website"], ["ZENITH", null], ["Other", "http://zenith.example/#top"], ["Third", null]));

        Assert.Equal(["already_exists", "already_exists", null, "duplicate_in_file"], first.Rows.Select(r => r.Reason));
        Assert.Equal(["already_exists", "already_exists", null], second.Rows.Select(r => r.Reason));
        Assert.Equal((3, 0, 0), await CountsAsync(api));
        Assert.Equal(("Acme", "Mapleton"), (await CompaniesAsync(api)).Where(c => c.Id == acme.Id).Select(c => (c.Name, c.City)).Single());
    }

    [Fact]
    public async Task Deleted_and_do_not_contact_companies_are_never_brought_back()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var gone = await api.CreateCompanyAsync("Gone Co", new { website = "gone.example" });
        Assert.Equal(HttpStatusCode.NoContent, (await api.SendAsync(HttpMethod.Delete, $"/api/v1/companies/{gone.Id}")).StatusCode);
        var optedOut = await api.CreateCompanyAsync("Opted Out", new { doNotContact = true });

        var report = await api.ImportAsync(Xlsx(["Company", "Website"],
            ["GONE CO", null], ["Gone Under Another Name", "https://www.gone.example/"], ["opted out", null]));

        Assert.Equal(["previously_deleted", "previously_deleted", "already_exists"], report.Rows.Select(r => r.Reason));
        var left = Assert.Single(await CompaniesAsync(api));
        Assert.Equal((optedOut.Id, true), (left.Id, left.DoNotContact));
        await using var db = TestDb.CreateContext(api.AccountId);
        Assert.Equal(2, await db.Companies.IgnoreQueryFilters().CountAsync(c => c.AccountId == api.AccountId));
    }

    [Fact]
    public async Task A_changed_file_is_409_and_saves_nothing()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var previewed = await api.ReportAsync(await api.PreviewImportAsync(Csv("Company\nAcme\n")));

        await ProblemAsync(await api.ConfirmImportAsync(Csv("Company\nAcme\nZenith\n"), previewed.FileHash), HttpStatusCode.Conflict, "file_changed");
        var noHash = await ProblemAsync(await api.ConfirmImportAsync(Csv("Company\nAcme\n"), null), HttpStatusCode.UnprocessableEntity, "validation_failed");

        Assert.True(noHash.GetProperty("errors").TryGetProperty("fileHash", out _));
        Assert.Equal((0, 0, 0), await CountsAsync(api));
    }

    [Fact]
    public async Task A_failure_midway_saves_nothing()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var file = Csv("Company,Person 1 Name,Why contact\nAcme,Ana,Fine\nZenith,Bo,Boom\n");
        var hash = (await api.ReportAsync(await api.PreviewImportAsync(file))).FileHash;

        // The database refuses this account's notes, which are written after its companies and people.
        await using var db = TestDb.CreateContext(accountId: null);
        await db.Database.ExecuteSqlRawAsync($"""
            CREATE FUNCTION fail_import_note() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'test failure'; END $$;
            CREATE TRIGGER fail_import_note BEFORE INSERT ON "Activities" FOR EACH ROW
                WHEN (NEW."AccountId" = '{api.AccountId}' AND NEW."Summary" LIKE '%Boom%') EXECUTE FUNCTION fail_import_note();
            """);
        try
        {
            await ProblemAsync(await api.ConfirmImportAsync(file, hash), HttpStatusCode.InternalServerError, "server_error");
            Assert.Equal((0, 0, 0), await CountsAsync(api));
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP FUNCTION fail_import_note() CASCADE");
        }

        // The same file goes in once the cause is gone.
        Assert.Equal(2, (await api.ReportAsync(await api.ConfirmImportAsync(file, hash))).Totals.Companies);
        Assert.Equal((2, 2, 2), await CountsAsync(api));
    }

    [Fact]
    public async Task Error_rows_are_left_out_and_reported_while_the_rest_is_saved()
    {
        var api = await CrmApi.SignUpAsync(factory);

        var report = await api.ImportAsync(Csv($"Company,City\nAcme,Mapleton\nZenith,{new string('c', 101)}\n"));

        Assert.Equal(new ImportTotals(1, 0, 0, 1), report.Totals);
        Assert.Contains("City", report.Rows[1].Message);
        Assert.Equal(["Acme"], (await CompaniesAsync(api)).Select(c => c.Name));
    }

    [Fact]
    public async Task Bad_files_are_422_with_a_clear_message()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var workbook = Xlsx(["Company"], ["Acme"]);
        var truncated = workbook.Content[..(workbook.Content.Length / 2)];
        var tooManyRows = "Company\n" + string.Concat(Enumerable.Range(0, ImportLimits.MaxRows + 1).Select(i => $"Company {i}\n"));

        (TestFile File, string Message)[] cases =
        [
            (new TestFile("prospects.pdf", workbook.Content), ".xlsx and .csv"),
            (new TestFile("prospects.xls", workbook.Content), ".xlsx and .csv"),
            (new TestFile("prospects.xlsx", "not a workbook"u8.ToArray()), "could not be read"),
            (new TestFile("prospects.xlsx", truncated), "could not be read"),
            (new TestFile("prospects.xlsx", EmptyZip()), "could not be read"),
            (new TestFile("prospects.csv", workbook.Content), "could not be read"),
            (new TestFile("prospects.csv", []), "Choose a file"),
            (Xlsx(["Name", "Phone"], ["Acme", "704-555-0111"]), "\"Company\" column"),
            (Xlsx(new Sheet("All", []), new Sheet("Other", ["Company"], ["Acme"])), "\"Company\" column"),
            (Csv(tooManyRows), "2000 rows"),
            (new TestFile("prospects.csv", new byte[ImportLimits.MaxFileBytes + 1]), "5 MB"),
        ];

        foreach (var (file, message) in cases)
        {
            foreach (var response in new[] { await api.PreviewImportAsync(file), await api.ConfirmImportAsync(file, Hash(file)) })
            {
                var problem = await ProblemAsync(response, HttpStatusCode.UnprocessableEntity, "validation_failed");
                Assert.Contains(message, problem.GetProperty("detail").GetString());
                Assert.True(problem.GetProperty("errors").TryGetProperty("file", out _));
            }
        }

        var noFile = await api.Http.PostAsync("/api/v1/import/companies/preview", new MultipartFormDataContent { { new StringContent("x"), "extraTag" } });
        await ProblemAsync(noFile, HttpStatusCode.UnprocessableEntity, "validation_failed");
        await ProblemAsync(await api.PreviewImportAsync(workbook, new string('t', 51)), HttpStatusCode.UnprocessableEntity, "validation_failed");
        Assert.Equal((0, 0, 0), await CountsAsync(api));
    }

    [Fact]
    public async Task The_row_limit_itself_is_allowed_and_blank_rows_do_not_count()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var rows = string.Concat(Enumerable.Range(0, ImportLimits.MaxRows).Select(i => $"Company {i},\n,\n"));

        var report = await api.ReportAsync(await api.PreviewImportAsync(Csv("Company,City\n" + rows)));

        Assert.Equal(ImportLimits.MaxRows, report.Totals.Companies);
        Assert.Equal((2, 4), (report.Rows[0].Row, report.Rows[1].Row));     // row numbers as the spreadsheet shows them
    }

    [Fact]
    public async Task Csv_is_read_as_utf8_with_quotes_commas_and_line_breaks()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var text = "company,PHONE,Why contact,Person 1 name\r\n\"Peña, Núñez & Co\",(704) 555-0111,\"Two\nlines; with \"\"quotes\"\"\u0000\",José Ibáñez\r\n";

        foreach (var file in new[] { Csv(text), new TestFile("bom.CSV", [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(text)]) })
        {
            var report = await api.ReportAsync(await api.PreviewImportAsync(file));
            Assert.Equal(("Peña, Núñez & Co", ImportRowAction.Create), report.Rows.Select(r => (r.Company, r.Action)).Single());
        }

        await api.ImportAsync(Csv(text));
        var company = Assert.Single(await CompaniesAsync(api));
        Assert.Equal(("Peña, Núñez & Co", "704-555-0111", "José Ibáñez"), (company.Name, company.Phone, company.PrimaryContact?.Name));
        var note = Assert.Single((await api.GetAsync<PagedResult<ActivityDto>>("/api/v1/activities")).Items);
        Assert.Equal("Why contact: Two\nlines; with \"quotes\"", note.Summary);
    }

    [Fact]
    public async Task Two_accounts_import_the_same_file_and_never_see_each_others_rows()
    {
        var mine = await CrmApi.SignUpAsync(factory);
        var theirs = await CrmApi.SignUpAsync(factory);
        var file = Seed("maple-county-prospects.xlsx");

        Assert.Equal(6, (await mine.ImportAsync(file, "mine")).Totals.Companies);
        Assert.Equal(6, (await theirs.ImportAsync(file, "theirs")).Totals.Companies);

        var myCompanies = await CompaniesAsync(mine);
        var theirCompanies = await CompaniesAsync(theirs);
        Assert.All(myCompanies, c => Assert.Contains("mine", c.Tags));
        Assert.All(theirCompanies, c => Assert.Contains("theirs", c.Tags));
        Assert.Empty(myCompanies.Select(c => c.Id).Intersect(theirCompanies.Select(c => c.Id)));
        Assert.Equal(HttpStatusCode.NotFound, (await mine.Http.GetAsync($"/api/v1/companies/{theirCompanies[0].Id}")).StatusCode);
    }

    [Fact]
    public async Task Import_requires_a_signed_in_user()
    {
        var file = Csv("Company\nAcme\n");
        var response = await factory.CreateBareClient().PostAsync("/api/v1/import/companies/preview", file.Form());
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Sample_files_show_every_case_they_are_meant_to()
    {
        var api = await CrmApi.SignUpAsync(factory);

        await api.ImportAsync(Seed("maple-county-prospects.xlsx"), "maple county");
        var cedar = await api.ImportAsync(Seed("cedar-county-prospects.xlsx"), "cedar county");

        // Harbor Light Electric is in both files.
        Assert.Equal(new ImportTotals(6, 6, 1, 0), cedar.Totals);
        Assert.Empty(cedar.IgnoredColumns);
        var companies = await CompaniesAsync(api);
        Assert.Equal(12, companies.Count);
        Assert.All(companies.Where(c => c.Phone is not null), c => Assert.Matches("^704-555-01[0-9]{2}$", c.Phone));
        Assert.DoesNotContain(companies, c => c.Website?.Contains('?') == true);
    }

    private static string Hash(TestFile file) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file.Content));

    private static byte[] EmptyZip()
    {
        using var stream = new MemoryStream();
        using (new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
        }

        return stream.ToArray();
    }

    private static async Task<IReadOnlyList<CompanyDto>> CompaniesAsync(CrmApi api) =>
        (await api.GetAsync<PagedResult<CompanyDto>>("/api/v1/companies?pageSize=100")).Items;

    private static async Task<(int Companies, int People, int Activities)> CountsAsync(CrmApi api) => (
        (await api.GetAsync<PagedResult<CompanyDto>>("/api/v1/companies")).TotalCount,
        (await api.GetAsync<PagedResult<PersonDto>>("/api/v1/people")).TotalCount,
        (await api.GetAsync<PagedResult<ActivityDto>>("/api/v1/activities")).TotalCount);
}

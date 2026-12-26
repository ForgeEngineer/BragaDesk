using System.Net;
using System.Text;
using System.Text.Json;
using BragaDesk.Application.Common.Paging;
using BragaDesk.Application.Features.Activities;
using BragaDesk.Application.Features.Companies;
using BragaDesk.Application.Features.Import;
using BragaDesk.Application.Features.People;
using BragaDesk.IntegrationTests.Crm;
using static BragaDesk.IntegrationTests.Crm.HttpAssert;
using static BragaDesk.IntegrationTests.Import.ImportFiles;

namespace BragaDesk.IntegrationTests.Import;

/// <summary>What the import screen adds to the import: the columns of a file, a choice of sheet and columns, the rows to fix and the new companies.</summary>
public sealed class ImportScreenTests(BragaDeskApiFactory factory) : IClassFixture<BragaDeskApiFactory>
{
    [Fact]
    public async Task Columns_come_with_an_example_and_a_suggestion_and_nothing_is_saved()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var file = Xlsx(["Business name", null!, "Mobile", "Contact", "Color"],
            ["Acme", null, null, null, "red"], ["Zenith", "loose value", 7045550111d, "Ana   Lima", null]);

        var info = await InspectAsync(api, file);

        Assert.Equal(["Prospects"], info.Sheets);
        Assert.Equal(("Prospects", 2), (info.Sheet, info.Rows));
        Assert.Equal(
            [
                new(0, "Business name", "Acme", ImportField.Company), new(1, "Column B", "loose value", ImportField.DontImport),
                new(2, "Mobile", "7045550111", ImportField.PersonPhone), new(3, "Contact", "Ana Lima", ImportField.PersonName),
                new(4, "Color", "red", ImportField.DontImport),
            ],
            info.Columns);
        Assert.Empty(await CompaniesAsync(api));
    }

    [Fact]
    public async Task Without_an_All_sheet_the_first_visible_one_is_suggested_and_any_can_be_chosen()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var file = Xlsx(new Sheet("North", ["Company"], ["Acme"]), new Sheet("South", ["Client"], ["Zenith"], ["Other"]));

        var first = await InspectAsync(api, file);
        Assert.Equal(["North", "South"], first.Sheets);
        Assert.Equal("North", first.Sheet);
        var south = await InspectAsync(api, file, " south ");
        Assert.Equal(("South", 2, "Client"), (south.Sheet, south.Rows, south.Columns.Single().Name));

        var report = await ImportAsync(api, file, """{"0":1}""", "South");
        Assert.Equal(("South", 2), (report.Sheet, report.Totals.Companies));
        Assert.Equal(["Other", "Zenith"], (await CompaniesAsync(api)).Select(c => c.Name));

        foreach (var step in new[] { "columns", "preview", "confirm", "errors" })
        {
            var problem = await ProblemAsync(await api.UploadAsync(step, file, fileHash: report.FileHash, sheet: "East"), HttpStatusCode.UnprocessableEntity, "validation_failed");
            Assert.True(problem.GetProperty("errors").TryGetProperty("sheet", out _), step);
        }
    }

    [Fact]
    public async Task A_sheet_called_All_is_suggested_wherever_it_is()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var info = await InspectAsync(api, Xlsx(new Sheet("North", ["Company"], ["Acme"]), new Sheet("all", ["Company"], ["Acme"], ["Zenith"])));
        Assert.Equal(("all", 2), (info.Sheet, info.Rows));
        Assert.Empty((await InspectAsync(api, Csv("Company\nAcme\n"))).Sheets);
    }

    [Fact]
    public async Task A_file_with_unknown_names_is_imported_as_chosen_by_hand()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var file = Csv("Cust.,Boss,Boss mail,Boss cell,Kind,Story\nAcme,Ana Lima,ana@acme.example,(704) 555-0111,VIP; Local,Met at the fair\nZenith,,,,,\n");
        await ProblemAsync(await api.PreviewImportAsync(file), HttpStatusCode.UnprocessableEntity, "validation_failed"); // by its names it can't be read

        var report = await ImportAsync(api, file, """{"0":1,"1":8,"2":10,"3":11,"4":13,"5":14}""");

        Assert.Equal(new ImportTotals(2, 1, 0, 0), report.Totals);
        var acme = (await CompaniesAsync(api)).Single(c => c.Name == "Acme");
        Assert.Equal(["vip", "local"], acme.Tags);
        var person = Assert.Single((await api.GetAsync<PagedResult<PersonDto>>("/api/v1/people")).Items);
        Assert.Equal(("Ana Lima", "ana@acme.example", "704-555-0111", true), (person.Name, person.Email, person.Phone, person.IsPrimaryContact));
        Assert.Equal("Story: Met at the fair", Assert.Single((await api.GetAsync<PagedResult<ActivityDto>>("/api/v1/activities")).Items).Summary);
    }

    [Fact]
    public async Task The_known_format_gives_the_same_import_with_the_suggested_columns()
    {
        var (old, screen) = (await CrmApi.SignUpAsync(factory), await CrmApi.SignUpAsync(factory));
        foreach (var name in new[] { "maple-county-prospects.xlsx", "cedar-county-prospects.xlsx" })
        {
            var file = Seed(name);
            var info = await InspectAsync(screen, file);
            Assert.Equal("All", info.Sheet);
            Assert.DoesNotContain(info.Columns, c => c.Suggested == ImportField.DontImport);

            var before = await old.ImportAsync(file, "tag");
            var after = await ImportAsync(screen, file, JsonSerializer.Serialize(info.Columns.ToDictionary(c => c.Index, c => (int)c.Suggested)), info.Sheet, "tag");
            Assert.Equal(Text(before with { ImportedUtc = null }), Text(after with { ImportedUtc = null }));
        }

        Assert.Equal(await EverythingAsync(old), await EverythingAsync(screen));
    }

    [Theory]
    [InlineData("""{"1":6}""", "name of the company")]
    [InlineData("""{"0":1,"1":1}""", "Only one column")]
    [InlineData("""{"0":1,"1":10}""", "name of the person")]
    [InlineData("""{"0":1,"9":6}""", "don't fit")]
    [InlineData("""{"0":77}""", "don't fit")]
    [InlineData("oops", "don't fit")]
    public async Task A_wrong_choice_of_columns_is_422_and_saves_nothing(string mapping, string message)
    {
        var api = await CrmApi.SignUpAsync(factory);
        var file = Csv("Company,Email\nAcme,hi@acme.example\n");
        var hash = (await api.ReportAsync(await api.PreviewImportAsync(file))).FileHash;

        foreach (var step in new[] { "preview", "confirm", "errors" })
        {
            var problem = await ProblemAsync(await api.UploadAsync(step, file, fileHash: hash, mapping: mapping), HttpStatusCode.UnprocessableEntity, "validation_failed");
            Assert.Contains(message, problem.GetProperty("errors").GetProperty("mapping")[0].GetString());
            Assert.Contains(message, problem.GetProperty("detail").GetString());
        }

        Assert.Empty(await CompaniesAsync(api));
    }

    [Fact]
    public async Task A_column_chosen_wrongly_shows_as_errors_in_the_preview()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var report = await api.ReportAsync(await api.UploadAsync("preview", Csv("Company,Web\nAcme,acme.example\nZenith,\n"), mapping: """{"0":1,"1":6}"""));

        Assert.Equal(new ImportTotals(1, 0, 0, 1), report.Totals);
        Assert.Equal("Web is not a valid email address.", report.Rows[0].Message);
    }

    [Fact]
    public async Task Rows_with_errors_can_be_downloaded_fixed_and_imported()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var file = new TestFile("my list.csv", Encoding.UTF8.GetBytes("Company,Email,Phone,Note\nAcme,ok@acme.example,,\n\"Peña, Núñez\",broken,+1 704 555 0111,\"=1+1\nsays \"\"hi\"\"\"\n,a@b.example,,\n"));
        const string mapping = """{"0":1,"1":6,"2":7,"3":14}""";
        var first = await ImportAsync(api, file, mapping);
        Assert.Equal(new ImportTotals(1, 0, 0, 2), first.Totals);

        var response = await api.UploadAsync("errors", file, mapping: mapping);
        await api.Http.ExpectAsync(response, HttpStatusCode.OK);
        Assert.Equal(("text/csv", "my list-to-fix.csv"), (response.Content.Headers.ContentType!.MediaType, response.Content.Headers.ContentDisposition!.FileName!.Trim('"')));
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.True(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble));
        var text = Encoding.UTF8.GetString(bytes[3..]);

        // Nothing in it starts a formula in Excel.
        Assert.Equal(
            "Company,Email,Phone,Note,What to fix\r\n\"Peña, Núñez\",broken,\" +1 704 555 0111\",\" =1+1\nsays \"\"hi\"\"\",Email is not a valid email address.\r\n,a@b.example,,,Company is empty.\r\n",
            text);

        var again = new TestFile("fixed.csv", Encoding.UTF8.GetBytes(text.Replace("broken", "fixed@acme.example").Replace("\r\n,", "\r\nZenith,")));
        var info = await InspectAsync(api, again);
        Assert.Equal(ImportField.DontImport, info.Columns.Single(c => c.Name == "What to fix").Suggested);
        Assert.Equal(new ImportTotals(2, 0, 0, 0), (await ImportAsync(api, again, mapping)).Totals);
        Assert.Equal("704-555-0111", (await CompaniesAsync(api)).Single(c => c.Name == "Peña, Núñez").Phone);
        Assert.Contains((await api.GetAsync<PagedResult<ActivityDto>>("/api/v1/activities")).Items, a => a.Summary == "Note: =1+1\nsays \"hi\"");

        // The column is not there twice after a second round.
        var second = await (await api.UploadAsync("errors", new TestFile("a.csv", Encoding.UTF8.GetBytes(text)))).Content.ReadAsStringAsync();
        Assert.Equal(1, second.Split("What to fix").Length - 1);
    }

    [Fact]
    public async Task The_companies_of_one_import_can_be_listed()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var earlier = await api.ImportAsync(Csv("Company\nEarlier\n"));
        await api.CreateCompanyAsync("By hand");
        var report = await api.ImportAsync(Csv("Company\nAcme\nZenith\nEarlier\n"));

        Assert.True(earlier.ImportedUtc < report.ImportedUtc);
        var at = Uri.EscapeDataString(report.ImportedUtc!.Value.ToString("O"));
        Assert.Equal(["Acme", "Zenith"], (await api.GetAsync<PagedResult<CompanyDto>>($"/api/v1/companies?importedFrom={at}&importedTo={at}")).Items.Select(c => c.Name));
        Assert.Equal(2, (await api.GetAsync<CompanyViewCounts>($"/api/v1/companies/view-counts?importedFrom={at}&importedTo={at}")).All);
        Assert.Null((await api.ImportAsync(Csv("Company\nAcme\n"))).ImportedUtc);
        Assert.Null((await api.ReportAsync(await api.PreviewImportAsync(Csv("Company\nNew\n")))).ImportedUtc);
    }

    [Fact]
    public async Task The_example_file_is_recognized_completely()
    {
        var api = await CrmApi.SignUpAsync(factory);
        var file = new TestFile("import-example.xlsx", File.ReadAllBytes(Path.Combine(RepositoryRoot, "src", "BragaDesk.PWA", "public", "help", "import-example.xlsx")));
        var info = await InspectAsync(api, file);

        Assert.DoesNotContain(info.Columns, c => c.Suggested == ImportField.DontImport);
        var report = await ImportAsync(api, file, JsonSerializer.Serialize(info.Columns.ToDictionary(c => c.Index, c => (int)c.Suggested)));
        Assert.Equal((0, 0), (report.Totals.Skipped, report.Totals.Errors));
        Assert.True(report.Totals.Companies >= 3 && report.Totals.People >= 3);
        Assert.All((await api.GetAsync<PagedResult<PersonDto>>("/api/v1/people")).Items, p => Assert.EndsWith(".example", p.Email));
    }

    [Fact]
    public async Task Bad_files_get_the_same_answers_when_looking_into_them()
    {
        var api = await CrmApi.SignUpAsync(factory);
        foreach (var (file, message) in new[]
                 {
                     (new TestFile("list.pdf", [1]), ".xlsx and .csv"), (new TestFile("list.xlsx", "no"u8.ToArray()), "could not be read"),
                     (new TestFile("list.csv", new byte[ImportLimits.MaxFileBytes + 1]), "5 MB"), (new TestFile("list.csv", []), "Choose a file"),
                 })
        {
            Assert.Contains(message, (await ProblemAsync(await api.UploadAsync("columns", file), HttpStatusCode.UnprocessableEntity, "validation_failed")).GetProperty("detail").GetString());
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateBareClient().PostAsync("/api/v1/import/companies/columns", Csv("Company\nA\n").Form())).StatusCode);
    }

    private static async Task<ImportFileInfo> InspectAsync(CrmApi api, TestFile file, string? sheet = null)
    {
        var response = await api.UploadAsync("columns", file, sheet: sheet);
        await api.Http.ExpectAsync(response, HttpStatusCode.OK);
        return (await response.Content.ReadFromJsonAsync<ImportFileInfo>())!;
    }

    private static async Task<CompanyImportReport> ImportAsync(CrmApi api, TestFile file, string mapping, string? sheet = null, string? tag = null)
    {
        var preview = await api.ReportAsync(await api.UploadAsync("preview", file, tag, sheet: sheet, mapping: mapping));
        var done = await api.ReportAsync(await api.UploadAsync("confirm", file, tag, preview.FileHash, sheet, mapping));
        Assert.Equal(preview.Totals, done.Totals);
        return done;
    }

    private static async Task<IReadOnlyList<CompanyDto>> CompaniesAsync(CrmApi api) =>
        (await api.GetAsync<PagedResult<CompanyDto>>("/api/v1/companies?pageSize=100")).Items;

    // Everything the two accounts hold, without ids and times.
    private static async Task<string> EverythingAsync(CrmApi api) => Text(new
    {
        Companies = (await CompaniesAsync(api)).Select(c => new { c.Name, c.Website, c.Phone, c.Email, c.Industry, c.City, c.State, c.Source, c.Status, c.Tags, Main = c.PrimaryContact?.Name }),
        People = (await api.GetAsync<PagedResult<PersonDto>>("/api/v1/people?pageSize=100")).Items.Select(p => new { p.Name, p.Title, p.Email, p.Phone, p.LinkedInUrl, p.CompanyName, p.IsPrimaryContact, p.Tags }),
        Notes = (await api.GetAsync<PagedResult<ActivityDto>>("/api/v1/activities?pageSize=100")).Items.Select(a => a.Summary).Order(),
    });

    private static string Text(object value) => JsonSerializer.Serialize(value);
}

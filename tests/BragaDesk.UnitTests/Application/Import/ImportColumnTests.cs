using BragaDesk.Application.Features.Import;
using BragaDesk.Application.Interfaces;
using static BragaDesk.Application.Features.Import.ImportField;

namespace BragaDesk.UnitTests.Application.Import;

/// <summary>People's own spreadsheets: what each column is taken for, and what a chosen column becomes.</summary>
public sealed class ImportColumnTests
{
    [Theory]
    [InlineData("Business name", Company)]
    [InlineData(" COMPANY  NAME ", Company)]
    [InlineData("CompanyName", Company)]
    [InlineData("Customer", Company)]
    [InlineData("Name", Company)]
    [InlineData("Empresa", Company)]
    public void The_company_goes_by_many_names(string header, ImportField expected) => Assert.Equal([expected, City], Suggest(header, "Town"));

    [Theory]
    [InlineData("Contact", PersonName)]
    [InlineData("First Name", PersonName)]
    [InlineData("Customer", PersonName)] // there is a better column for the company
    [InlineData("E-Mail", Email)]
    [InlineData("Teléfono", Phone)]
    [InlineData("Web Site", Website)]
    [InlineData("Type of business", Industry)]
    [InlineData("LinkedIn Profile", Note)]   // nobody to give it to
    [InlineData("Mobile", Phone)]            // nor this, so the company gets it
    [InlineData("Position", Note)]
    [InlineData("Comments", Note)]
    [InlineData("Zip Code", ZipCode)]
    [InlineData("ZIP", ZipCode)]
    [InlineData("ZIP/Postal Code", ZipCode)]
    [InlineData("Código postal", ZipCode)]
    [InlineData("Tags", ImportField.Tag)]
    [InlineData("What to fix", DontImport)]
    [InlineData("Invoice total", DontImport)]
    [InlineData(null, DontImport)]
    public void Common_names_are_recognized(string? header, ImportField expected) => Assert.Equal([Company, expected], Suggest("Business", header));

    [Fact]
    public void With_a_person_in_the_file_their_details_go_to_them() =>
        Assert.Equal(
            [Company, PersonName, PersonTitle, PersonEmail, PersonPhone, LinkedIn, Email, Phone, Note],
            Suggest("Client", "Owner", "Job Title", "Contact Email", "Cell #", "LinkedIn", "Email", "Phone", "Phone 2"));

    [Fact]
    public void A_name_that_only_contains_a_known_word_is_taken_by_its_first_value() =>
        Assert.Equal(
            [Company, Email, DontImport, Note, Phone], // the second address has nobody to go to
            ImportColumns.Suggest(["Company", "Email (billing)", "Email sent", "Owner's personal email", "Reception phone"], ["A", "a@b.example", "yes", "c@b.example", "704-555-0111"]));

    [Fact]
    public void Unknown_names_chosen_by_hand_make_a_company_with_its_people()
    {
        var draft = Map(
            [
                ("Cust.", "Acme Roofing", Company), ("WWW", "acme.example/?ad=1", Website), ("Burg", "Mapleton", City), ("Tel A", "(704) 555-0111", Phone), ("Tel B", "704-555-0112", Phone),
                ("Boss first", "Ana", PersonName), ("Their job", "Owner", PersonTitle), ("Their mail", "ana@acme.example", PersonEmail), ("Their cell", "7045550113", PersonPhone),
                ("Helper", "Bo Reyes", PersonName), ("In", "https://l.example/bo", LinkedIn), ("Kind", "VIP; Downtown", ImportField.Tag), ("Story", "Met at the fair", Note), ("Balance", "12", DontImport),
            ],
            "spring list").Draft!;

        Assert.Equal(("Acme Roofing", "acme.example/", "Mapleton", "704-555-0111"), (draft.Name, draft.Website, draft.City, draft.Phone));
        Assert.Equal([("Ana", "Owner", "ana@acme.example", "704-555-0113", null), ("Bo Reyes", null, null, null, "https://l.example/bo")],
            draft.People.Select(p => (p.Name, p.Title, p.Email, p.Phone, p.LinkedInUrl)));
        Assert.Equal(["vip", "downtown", "spring list"], draft.Tags);
        Assert.Equal("Story: Met at the fair\nTel B: 704-555-0112", draft.Note); // the second phone is not lost
    }

    [Fact]
    public void First_and_last_name_are_one_person_in_either_order()
    {
        Assert.Equal(["Ana Lima"], Names(("First name", "Ana"), ("Last name", "Lima")));
        Assert.Equal(["Ana Lima"], Names(("Last name", "Lima"), ("First name", "Ana")));
        Assert.Equal(["Ana Lima"], Names(("First", "Ana"), ("Last", "Lima")));
        Assert.Equal(["Ana Lima"], Names(("Owner's first name", "Ana"), ("Owner's last name", "Lima")));
        Assert.Equal(["Ana Lima"], Names(("Nombre", "Ana"), ("Apellidos", "Lima")));
        Assert.Equal(["Lima"], Names(("First name", null), ("Last name", "Lima")));
        Assert.Equal(["Ana Lima", "Bo Reyes"], Names(("First name 1", "Ana"), ("First name 2", "Bo"), ("Last name 1", "Lima"), ("Last name 2", "Reyes")));

        static IEnumerable<string> Names(params (string, string?)[] cells) =>
            Map([("Company", "Acme", Company), .. cells.Select(c => (c.Item1, c.Item2, PersonName))]).Draft!.People.Select(p => p.Name);
    }

    [Fact]
    public void Details_go_to_the_person_with_the_same_number()
    {
        var people = Map([
            ("Company", "Acme", Company), ("Contact 1", "Ana", PersonName), ("Contact 2", "Bo", PersonName),
            ("Email 1", "ana@acme.example", PersonEmail), ("Email 2", "bo@acme.example", PersonEmail)]).Draft!.People;

        Assert.Equal([("Ana", "ana@acme.example"), ("Bo", "bo@acme.example")], people.Select(p => (p.Name, p.Email)));
    }

    [Fact]
    public void Details_stay_with_the_columns_of_the_known_format_too()
    {
        var draft = Map([
            ("Company", "Acme", Company), ("Contact name", "Ana Lima", PersonName), ("Contact role", "Owner", PersonTitle), ("Contact email", "ana@acme.example", PersonEmail)]).Draft!;
        Assert.Equal(("Ana Lima", "Owner", "ana@acme.example"), draft.People.Select(p => (p.Name, p.Title, p.Email)).Single());

        // "Contact role" without "Contact name" belongs to whoever the file does name.
        draft = Map([("Company", "Acme", Company), ("Boss", "Ana Lima", PersonName), ("Contact role", "Owner", PersonTitle)]).Draft!;
        Assert.Equal(("Ana Lima", "Owner"), draft.People.Select(p => (p.Name, p.Title)).Single());
    }

    [Fact]
    public void What_belongs_to_nobody_in_a_row_goes_into_the_note()
    {
        var draft = Map([("Company", "Acme", Company), ("Who", null, PersonName), ("Their mail", "ana@acme.example", PersonEmail)]).Draft!;
        Assert.Empty(draft.People);
        Assert.Equal("Their mail: ana@acme.example", draft.Note);
    }

    [Fact]
    public void Problems_use_the_names_of_the_file()
    {
        var row = Map([("Cust.", null, Company), ("Their mail", "n/a", PersonEmail), ("Burg", new string('c', 101), City), ("Who", "Ana", PersonName),
            ("Kind", string.Join(',', Enumerable.Range(0, 21)), ImportField.Tag)]);

        Assert.Null(row.Draft);
        Assert.Equal(
            ["Company is empty.", "There are more than 20 tags.", "Burg is longer than 100 characters.", "Their mail is not a valid email address."],
            row.Problems);
    }

    [Theory]
    [InlineData("{}", "name of the company")]
    [InlineData("""{"0":1,"1":1}""", "Only one column")]
    [InlineData("""{"0":1,"1":10}""", "name of the person")]
    [InlineData("""{"0":1,"7":2}""", "don't fit")]
    public void A_wrong_choice_is_refused_in_plain_words(string json, string message)
    {
        var chosen = ImportMapping.Parse(json).Value!;
        Assert.Contains(message, ImportMapping.Problem(chosen, ["A", "B"])!.FieldErrors!["mapping"].Single());
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("null")]
    [InlineData("[1,2]")]
    [InlineData("""{"a":1}""")]
    [InlineData("""{"-1":1}""")]
    [InlineData("""{"0":99}""")]
    [InlineData("""{"0":0}""")]
    public void Anything_else_is_refused_too(string json) => Assert.True(ImportMapping.Parse(json).IsFailure);

    [Fact]
    public void Nothing_chosen_means_by_the_column_names() => Assert.Null(ImportMapping.Parse(" ").Value);

    [Theory]
    [InlineData("  Two   words ", 0, "Two words")]
    [InlineData(null, 2, "Column C")]
    [InlineData(" ", 27, "Column AB")]
    public void Columns_without_a_name_get_one(string? header, int index, string expected) => Assert.Equal(expected, ImportColumns.Label(header, index));

    private static ImportField[] Suggest(params string?[] header) => ImportColumns.Suggest(header, []);

    private static MappedRow Map((string Column, string? Value, ImportField Field)[] cells, string? extraTag = null) =>
        new CompanySheetMapper(cells.Select(c => c.Column).ToList(), cells.Select((c, i) => (c.Field, i)).ToDictionary(c => c.i, c => c.Field))
            .Map(new SpreadsheetRow(2, cells.Select(c => c.Value).ToList()), extraTag);
}

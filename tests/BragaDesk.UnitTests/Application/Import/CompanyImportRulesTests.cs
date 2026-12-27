using BragaDesk.Application.Features.Import;
using BragaDesk.Application.Interfaces;

namespace BragaDesk.UnitTests.Application.Import;

/// <summary>Mapping (sheet row → draft) and planning (create, skip or error), without files or a database.</summary>
public sealed class CompanyImportRulesTests
{
    [Fact]
    public void Headers_match_by_name_in_any_order_and_case_and_unknown_ones_are_reported()
    {
        var mapper = new CompanySheetMapper(["phone", " person  1 NAME ", "Notes", "COMPANY", "Person 1 LinkedIn", null, "Company"]);

        var draft = mapper.Map(new SpreadsheetRow(2, ["(704) 555-0111", "Ana Lima", "x", "Acme", "https://l.example/ana"]), null).Draft!;

        Assert.Equal(("Acme", "704-555-0111"), (draft.Name, draft.Phone));
        Assert.Equal(("Ana Lima", "https://l.example/ana"), (draft.People[0].Name, draft.People[0].LinkedInUrl));
        Assert.Equal(["Notes", "Company"], mapper.IgnoredColumns);
        Assert.False(new CompanySheetMapper(["Name", "Phone"]).HasCompanyColumn);
    }

    [Fact]
    public void Row_maps_fields_tags_people_and_note()
    {
        var draft = Map("juniper county",
            ("Company", " Acme Roofing "), ("Industry", "Roofing"), ("Segment", "2-East"), ("People confidence", "High"),
            ("Person 1 Name", "Ana Lima"), ("Person 1 Title", "Owner"), ("Person 3 Name", "Bo Reyes"),
            ("Contact name", "ANA, LIMA"), ("Contact role", "Owner"),
            ("Why contact", "Met at the fair"), ("Date added", "2026-12-15")).Draft!;

        Assert.Equal(("Acme Roofing", "Roofing"), (draft.Name, draft.Industry));
        Assert.Equal(["east", "juniper county"], draft.Tags);       // industry is a field, not a tag
        Assert.Equal(["Ana Lima", "Bo Reyes"], draft.People.Select(p => p.Name));
        Assert.All(draft.People, p => Assert.Equal(["confidence-high"], p.Tags));
        Assert.Equal("Why contact: Met at the fair\nDate added: 2026-12-15", draft.Note);
    }

    [Fact]
    public void Contact_is_an_extra_person_only_when_it_is_someone_else()
    {
        var draft = Map(null, ("Company", "Acme"), ("Person 1 Name", "Ana Lima"), ("Contact name", "Bo Reyes"), ("Contact role", "Manager")).Draft!;
        Assert.Equal([("Ana Lima", null), ("Bo Reyes", "Manager")], draft.People.Select(p => (p.Name, p.Title)));

        Assert.Equal(["Bo Reyes"], Map(null, ("Company", "Acme"), ("Contact name", "Bo Reyes")).Draft!.People.Select(p => p.Name));
    }

    [Fact]
    public void Real_file_maximum_lengths_are_accepted()
    {
        var row = Map(null,
            ("Company", new string('c', 67)), ("Industry", new string('i', 85)), ("Email", new string('e', 30) + "@acme.example"),
            ("Website", "https://acme.example/?gclid=" + new string('x', 400)),
            ("Person 1 Name", "Ana"), ("Person 1 Title", new string('t', 75)), ("Person 1 LinkedIn URL", "https://" + new string('l', 68)));

        Assert.Empty(row.Problems);
        Assert.Equal("https://acme.example/", row.Draft!.Website);
    }

    [Fact]
    public void Bad_rows_say_everything_that_is_wrong()
    {
        var row = Map(null, ("City", new string('c', 101)), ("Email", "not an email"));

        Assert.Null(row.Draft);
        Assert.Equal(["Company is empty.", "Email is not a valid email address.", "City is longer than 100 characters."], row.Problems);
    }

    [Fact]
    public void Duplicates_match_by_website_then_name_within_the_file_and_the_account()
    {
        var plan = Plan(
            [new ExistingCompany("Old Name", "http://acme.example", false), new ExistingCompany("Zenith Bakery", null, false)],
            ("Acme", "https://www.acme.example/?x=1"),          // existing website, other name
            (" zenith BAKERY ", "https://zenith.example"),      // existing name
            ("New One", "https://new.example"),
            ("New One Again", "new.example/"),                  // website of row 4
            ("NEW ONE", null),                                  // name of row 4
            ("Someone Else", "https://zenith.example"));        // website of row 3, itself skipped

        Assert.Equal(["New One"], plan.ToCreate.Select(d => d.Name));
        Assert.Equal(
            [
                (2, ImportReasons.AlreadyExists), (3, ImportReasons.AlreadyExists), (4, null),
                (5, ImportReasons.DuplicateInFile), (6, ImportReasons.DuplicateInFile), (7, ImportReasons.DuplicateInFile),
            ],
            plan.Rows.Select(r => (r.Row, r.Reason)));
        Assert.Equal(new ImportTotals(1, 0, 5, 0), plan.Totals);
    }

    [Fact]
    public void Deleted_matches_are_skipped_as_previously_deleted_unless_a_live_company_matches_too()
    {
        var plan = Plan(
            [
                new ExistingCompany("Gone", "gone.example", true),
                new ExistingCompany("Back", "back.example", true),
                new ExistingCompany("Back", "back.example", false),
            ],
            ("gone", null), ("Other", "https://gone.example"), ("Back", null));

        Assert.Empty(plan.ToCreate);
        Assert.Equal([ImportReasons.PreviouslyDeleted, ImportReasons.PreviouslyDeleted, ImportReasons.AlreadyExists], plan.Rows.Select(r => r.Reason));
    }

    [Fact]
    public void An_error_row_does_not_block_a_later_good_row_of_the_same_company()
    {
        var bad = Map(null, ("Company", "Acme"), ("Email", "nope"));
        var good = Map(null, ("Company", "Acme"));

        var plan = CompanyImportPlanner.Plan([bad, good], []);

        Assert.Equal([ImportRowAction.Error, ImportRowAction.Create], plan.Rows.Select(r => r.Action));
    }

    private static MappedRow Map(string? extraTag, params (string Column, string Value)[] cells) =>
        new CompanySheetMapper(cells.Select(c => c.Column).ToList()).Map(new SpreadsheetRow(2, cells.Select(c => c.Value).ToList()), extraTag);

    private static CompanyImportPlan Plan(ExistingCompany[] existing, params (string Name, string? Website)[] rows)
    {
        var mapper = new CompanySheetMapper(["Company", "Website"]);
        return CompanyImportPlanner.Plan(rows.Select((r, i) => mapper.Map(new SpreadsheetRow(i + 2, [r.Name, r.Website]), null)), existing);
    }
}

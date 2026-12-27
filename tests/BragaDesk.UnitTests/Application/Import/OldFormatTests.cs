using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using BragaDesk.Application.Features.Import;
using BragaDesk.Application.Interfaces;
using BragaDesk.Infrastructure.Import;
using Microsoft.Extensions.Logging.Abstractions;

namespace BragaDesk.UnitTests.Application.Import;

/// <summary>
/// Files in the format the import has always read. old-format.json was written by the code from before the import
/// screen: every draft, problem and ignored column must still be the same. Since then only sample texts were replaced in
/// it, by hand; never write it again with the code of today.
/// </summary>
public sealed class OldFormatTests
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private static string Folder { get; } = Path.Combine(TestPaths.Root, "tests", "BragaDesk.UnitTests", "Application", "Import");

    [Fact]
    public void By_the_column_names_nothing_changed() => Assert.Equal(Expected, Describe((sheet, tag) => Import(sheet, tag, mapping: null)));

    /// <summary>The import screen sends what it suggests for every column. For the known format that must be the same import.</summary>
    [Fact]
    public void With_the_suggested_columns_nothing_changed_either()
    {
        // "Mobile" and "Notes" are not of the known format. The screen suggests something for them, so here they are left out by hand.
        string[] notOfTheFormat = ["Mobile", "Notes"];
        Assert.Equal(Expected, Describe((sheet, tag) =>
        {
            var header = sheet[0].Cells;
            var suggested = ImportColumns.Suggest(header, []);
            return Import(sheet, tag, header[0] == "Name"
                ? null // the one sheet that is not of the known format
                : suggested.Select((field, i) => (field, i)).Where(c => !notOfTheFormat.Contains(header[c.i])).ToDictionary(c => c.i, c => c.field));
        }));
    }

    private static string Expected => File.ReadAllText(Path.Combine(Folder, "old-format.json")).ReplaceLineEndings("\n");

    private static object Import(IReadOnlyList<SpreadsheetRow> sheet, string? tag, IReadOnlyDictionary<int, ImportField>? mapping)
    {
        var mapper = new CompanySheetMapper(sheet[0].Cells, mapping);
        return new { mapper.HasCompanyColumn, mapper.IgnoredColumns, Rows = sheet.Skip(1).Select(r => mapper.Map(r, tag)) };
    }

    private static string Describe(Func<IReadOnlyList<SpreadsheetRow>, string?, object> import) =>
        JsonSerializer.Serialize(Sheets().ToDictionary(s => s.Name, s => import(s.Rows, s.Tag)), Json).ReplaceLineEndings("\n") + "\n";

    private static IEnumerable<(string Name, IReadOnlyList<SpreadsheetRow> Rows, string? Tag)> Sheets()
    {
        var reader = new ExcelSpreadsheetReader(NullLogger<ExcelSpreadsheetReader>.Instance);
        foreach (var name in new[] { "maple-county-prospects", "cedar-county-prospects" })
        {
            var content = File.ReadAllBytes(Path.Combine(TestPaths.Root, "seed", name + ".xlsx"));
            yield return (name, reader.Read(content, SpreadsheetFormat.Xlsx, CompanySheetMapper.AllSheet, 100).Value.Rows, name[..5]);
        }

        yield return ("everything", Rows(
            ["company", " Person  2 name", "PERSON 1 NAME", "Person 1 Title", "Person 1 LinkedIn", "Person 1 LinkedIn URL", "Person 2 Title", "Contact name", "Contact role",
             "People confidence", "Segment", "Why contact", "Approx size", "Contact page URL", "Source URL", "People source URLs", "Date added", "Email", "Phone", "Website",
             "City", "State", "Industry", "Mobile", null, "Company", "Notes"],
            ["Acme", "Bo Reyes", "Ana Lima", "Owner", "https://l.example/old", "https://l.example/new", "Clerk", "ana, LIMA", "Boss",
             "high - on the site", "3-West", "Met at the fair", "1-10", "https://a.example/c", "https://a.example/s", "https://a.example/1; https://a.example/2", "2026-12-15",
             "hi@acme.example", "+1 (704) 555.0111", "https://acme.example/?x=1#y", "Mapleton", "NC", "Roofing", "704-555-0112", "no name", "Other", "Left out"],
            ["Contact only", null, null, "Title without a name", null, null, null, "Cy Moss", "Manager", "unknown", "North, East", null, null, null, null, null, null, null, "ext. 5"],
            ["Older link", null, "Di Poe", null, "https://l.example/di", null, null, "Di Poe"],
            [null, new string('n', 300), null, null, null, null, null, null, null, null, new string('s', 60), null, null, null, null, null, null, "not an email", new string('5', 60)],
            ["Long note", null, null, null, null, null, null, null, null, null, null, new string('w', 2500), "11-25", null, null, string.Join("; ", Enumerable.Range(0, 200).Select(i => $"https://a.example/{i}"))]), null);
        yield return ("no company", Rows(["Name", "Phone"], ["Acme", "704-555-0111"]), "x");
    }

    private static List<SpreadsheetRow> Rows(params string?[][] rows) => rows.Select((r, i) => new SpreadsheetRow(i + 1, r)).ToList();
}

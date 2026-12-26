using System.Text;
using ClosedXML.Excel;

namespace BragaDesk.IntegrationTests.Import;

/// <summary>A file to upload.</summary>
internal sealed record TestFile(string Name, byte[] Content)
{
    public MultipartFormDataContent Form(string? extraTag = null, string? fileHash = null, string? sheet = null, string? mapping = null)
    {
        var form = new MultipartFormDataContent { { new ByteArrayContent(Content), "file", Name } };
        foreach (var (name, value) in new[] { ("extraTag", extraTag), ("fileHash", fileHash), ("sheet", sheet), ("mapping", mapping) })
        {
            if (value is not null)
            {
                form.Add(new StringContent(value), name);
            }
        }

        return form;
    }
}

/// <summary>Builds sample workbooks (ClosedXML) and CSV files. Every company and person is invented.</summary>
internal static class ImportFiles
{
    /// <summary>One sheet: the column names, then the rows (a null cell stays empty).</summary>
    public sealed record Sheet(string Name, string[] Columns, params object?[][] Rows);

    public static TestFile Xlsx(params Sheet[] sheets)
    {
        using var workbook = new XLWorkbook();
        foreach (var sheet in sheets)
        {
            var target = workbook.AddWorksheet(sheet.Name);
            foreach (var (cells, row) in sheet.Rows.Prepend(sheet.Columns).Select((r, i) => (r, i + 1)))
            {
                for (var i = 0; i < cells.Length; i++)
                {
                    target.Cell(row, i + 1).Value = XLCellValue.FromObject(cells[i]);
                }
            }
        }

        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        return new TestFile("prospects.xlsx", stream.ToArray());
    }

    public static TestFile Xlsx(string[] columns, params object?[][] rows) => Xlsx(new Sheet("Prospects", columns, rows));

    public static TestFile Csv(string text) => new("prospects.csv", new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text));

    /// <summary>A sample file from the repository's seed/ folder.</summary>
    public static TestFile Seed(string name) => new(name, File.ReadAllBytes(Path.Combine(RepositoryRoot, "seed", name)));

    public static string RepositoryRoot { get; } = FindRoot();

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "BragaDesk.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"BragaDesk.slnx was not found above {AppContext.BaseDirectory}.");
    }
}

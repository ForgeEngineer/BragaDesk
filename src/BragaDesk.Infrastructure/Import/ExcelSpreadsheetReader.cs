using System.Globalization;
using System.IO.Compression;
using System.Text;
using BragaDesk.Application.Common.Diagnostics;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Features.Import;
using BragaDesk.Application.Interfaces;
using ExcelDataReader;
using Microsoft.Extensions.Logging;

namespace BragaDesk.Infrastructure.Import;

/// <summary>Reads .xlsx and .csv with ExcelDataReader (the only place that uses it).</summary>
public sealed class ExcelSpreadsheetReader(ILogger<ExcelSpreadsheetReader> logger) : ISpreadsheetReader
{
    /// <summary>An .xlsx is a zip: one that unpacks to more than this is refused before it can fill the memory.</summary>
    private const long MaxUnpackedBytes = 200L * 1024 * 1024;

    static ExcelSpreadsheetReader() =>
        // ExcelDataReader's default settings name code page 1252, which .NET only knows after this call.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public Result<SpreadsheetSheet> Read(byte[] content, SpreadsheetFormat format, string preferredSheet, int maxRows) =>
        Open<SpreadsheetSheet>(content, format, () =>
        {
            using var stream = new MemoryStream(content, writable: false);
            if (format == SpreadsheetFormat.Csv)
            {
                using var csv = ExcelReaderFactory.CreateCsvReader(stream, new ExcelReaderConfiguration
                {
                    FallbackEncoding = Encoding.UTF8,
                    AutodetectSeparators = [','],
                });
                return new SpreadsheetSheet(null, ReadRows(csv, maxRows));
            }

            if (UnpackedSize(content) > MaxUnpackedBytes)
            {
                return ImportErrors.TooLarge;
            }

            using var workbook = ExcelReaderFactory.CreateOpenXmlReader(stream);
            MoveToSheet(workbook, preferredSheet);
            return new SpreadsheetSheet(workbook.Name, ReadRows(workbook, maxRows));
        });

    public Result<IReadOnlyList<string>> SheetNames(byte[] content) =>
        Open<IReadOnlyList<string>>(content, SpreadsheetFormat.Xlsx, () =>
        {
            if (UnpackedSize(content) > MaxUnpackedBytes)
            {
                return ImportErrors.TooLarge;
            }

            using var stream = new MemoryStream(content, writable: false);
            using var workbook = ExcelReaderFactory.CreateOpenXmlReader(stream);
            var names = new List<string>();
            do
            {
                if (workbook.VisibleState == "visible")
                {
                    names.Add(workbook.Name);
                }
            }
            while (workbook.NextResult());

            return names;
        });

    private Result<T> Open<T>(byte[] content, SpreadsheetFormat format, Func<Result<T>> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex)
        {
            // A damaged file can make the parser throw almost anything, and it is always the file's fault here.
            logger.LogWarning("An import file ({Format}, {Bytes} bytes) could not be read: {Exception}", format, content.Length, SafeException.Describe(ex));
            return ImportErrors.Unreadable;
        }
    }

    // Leaves the reader on the preferred sheet, or on the first one when there is none by that name.
    private static void MoveToSheet(IExcelDataReader workbook, string preferredSheet)
    {
        do
        {
            if (string.Equals(workbook.Name?.Trim(), preferredSheet, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
        }
        while (workbook.NextResult());

        workbook.Reset();
    }

    private static List<SpreadsheetRow> ReadRows(IExcelDataReader reader, int maxRows)
    {
        var rows = new List<SpreadsheetRow>();
        for (var number = 1; rows.Count < maxRows && reader.Read(); number++)
        {
            var cells = new string?[reader.FieldCount];
            for (var i = 0; i < cells.Length; i++)
            {
                cells[i] = Text(reader.GetValue(i));
            }

            if (Array.Exists(cells, c => c is not null))
            {
                rows.Add(new SpreadsheetRow(number, cells));
            }
        }

        return rows;
    }

    private static string? Text(object? value)
    {
        var text = value switch
        {
            null => null,
            string s => s,
            DateTime { TimeOfDay.Ticks: 0 } date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateTime date => date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
            // A phone number typed as a number must not come out as 7.04E+09.
            double number when Math.Abs(number) < 1e15 && Math.Truncate(number) == number => number.ToString("F0", CultureInfo.InvariantCulture),
            IFormattable other => other.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString(),
        };

        // PostgreSQL text cannot hold NUL, and no other control character except line breaks and tabs belongs in a cell.
        text = text is null ? null : string.Concat(text.Where(c => !char.IsControl(c) || c is '\n' or '\t'));
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static long UnpackedSize(byte[] content)
    {
        using var zip = new ZipArchive(new MemoryStream(content, writable: false), ZipArchiveMode.Read);
        return zip.Entries.Sum(e => e.Length);
    }
}

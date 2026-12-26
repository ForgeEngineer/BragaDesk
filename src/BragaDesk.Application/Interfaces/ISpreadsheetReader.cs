using BragaDesk.Application.Common.Results;

namespace BragaDesk.Application.Interfaces;

public enum SpreadsheetFormat
{
    Xlsx,

    /// <summary>Comma-separated, UTF-8.</summary>
    Csv,
}

/// <summary>One row with something in it. <see cref="Number"/> is its 1-based row in the file; blank cells are null.</summary>
public sealed record SpreadsheetRow(int Number, IReadOnlyList<string?> Cells);

/// <summary>The rows of one sheet, blank rows left out. <see cref="Name"/> is null for a .csv.</summary>
public sealed record SpreadsheetSheet(string? Name, IReadOnlyList<SpreadsheetRow> Rows);

/// <summary>Turns an uploaded file into rows of text. Knows nothing about companies.</summary>
public interface ISpreadsheetReader
{
    /// <summary>
    /// Reads the sheet named <paramref name="preferredSheet"/> (any case) if there is one, otherwise the first sheet;
    /// never more than one. Stops after <paramref name="maxRows"/> non-blank rows. A file that cannot be read is a
    /// 422 error, not an exception.
    /// </summary>
    Result<SpreadsheetSheet> Read(byte[] content, SpreadsheetFormat format, string preferredSheet, int maxRows);

    /// <summary>The names of the sheets of an .xlsx, in order, hidden ones left out.</summary>
    Result<IReadOnlyList<string>> SheetNames(byte[] content);
}

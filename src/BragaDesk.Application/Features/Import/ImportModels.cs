namespace BragaDesk.Application.Features.Import;

/// <summary>An uploaded file. <see cref="Content"/> is empty when <see cref="Length"/> is over the limit (it is not read).</summary>
public sealed record ImportFile(string Name, long Length, byte[] Content);

/// <summary>What happens to a row. Sent as an integer.</summary>
public enum ImportRowAction
{
    Create = 1,
    Skip = 2,
    Error = 3,
}

/// <summary>Stable reasons for a skipped or error row.</summary>
public static class ImportReasons
{
    public const string AlreadyExists = "already_exists";
    public const string DuplicateInFile = "duplicate_in_file";
    public const string PreviouslyDeleted = "previously_deleted";
    public const string InvalidRow = "invalid_row";
}

/// <summary>
/// One row of the file. <see cref="Row"/> is its row number in the sheet; <see cref="Reason"/> is a stable code and
/// <see cref="Message"/> says it in words (both null for a created row).
/// </summary>
public sealed record ImportRowResult(int Row, string? Company, ImportRowAction Action, int People, string? Reason, string? Message);

/// <summary>Companies and people to create (preview) or created (confirm); rows skipped; rows with errors.</summary>
public sealed record ImportTotals(int Companies, int People, int Skipped, int Errors);

/// <summary>
/// Result of a preview (nothing saved) or a confirm (saved). <see cref="FileHash"/> is the file's SHA-256 (hex), sent
/// back with the confirm. <see cref="IgnoredColumns"/> lists the headers the import does not know, so a misspelt one is noticed.
/// <see cref="ImportedUtc"/> is the creation time of the new companies, only after a confirm that added some.
/// </summary>
public sealed record CompanyImportReport(
    string FileHash,
    string? Sheet,
    IReadOnlyList<string> IgnoredColumns,
    ImportTotals Totals,
    IReadOnlyList<ImportRowResult> Rows,
    DateTime? ImportedUtc = null);

/// <summary>
/// What the person decides about a file: its sheet (null: "All", else the first), what each column becomes (JSON, see
/// <see cref="ImportMapping"/>; null: by the column names) and a tag for every company.
/// </summary>
public sealed record ImportChoices(string? ExtraTag, string? Sheet = null, string? Mapping = null);

/// <summary>One column of the chosen sheet: <see cref="Index"/> is its place (0 = first), <see cref="Suggested"/> our guess.</summary>
public sealed record ImportColumn(int Index, string Name, string? Example, ImportField Suggested);

/// <summary>What is in a file, before anything is decided. <see cref="Sheets"/> is empty for a .csv.</summary>
public sealed record ImportFileInfo(IReadOnlyList<string> Sheets, string? Sheet, int Rows, IReadOnlyList<ImportColumn> Columns);

/// <summary>A .csv to download.</summary>
public sealed record CsvFile(string Name, byte[] Content);

/// <summary>A company already in the account, as far as duplicate checks need it.</summary>
public sealed record ExistingCompany(string Name, string? Website, bool IsDeleted);

/// <summary>A cleaned, valid row, ready to become a company with its people and note.</summary>
public sealed record CompanyDraft(
    string Name,
    string? Website,
    string? Phone,
    string? Email,
    string? Industry,
    string? City,
    string? State,
    IReadOnlyList<string> Tags,
    IReadOnlyList<PersonDraft> People,
    string? Note,
    string? ZipCode = null);

public sealed record PersonDraft(string Name, string? Title, string? LinkedInUrl, IReadOnlyList<string> Tags, string? Email = null, string? Phone = null);

using BragaDesk.Application.Common.Results;

namespace BragaDesk.Application.Features.Import;

/// <summary>Whole-file problems: 422 <c>validation_failed</c> on the <c>file</c> field, with the message as the detail too.</summary>
public static class ImportErrors
{
    public static Error Missing { get; } = File("Choose a file to import.");

    public static Error WrongType { get; } = File("Only .xlsx and .csv files can be imported.");

    public static Error TooLarge { get; } = File($"The file is larger than {ImportLimits.MaxFileMegabytes} MB. Split it into smaller files.");

    public static Error Unreadable { get; } = File("The file could not be read. It may be damaged, or not really the type its name says. Open it, save it again and retry.");

    public static Error NoCompanyColumn { get; } = File($"The file has no \"{ImportColumns.Company}\" column. The first row must hold the column names.");

    public static Error TooManyRows { get; } = File($"The file has more than {ImportLimits.MaxRows} rows. Split it into smaller files.");

    public static Error NoSuchSheet { get; } = Field("sheet", "This file has no sheet with that name. Choose another one.");

    public static Error WrongMapping { get; } = Field("mapping", "The chosen columns don't fit this file. Choose the file again.");

    public static Error CompanyNotChosen { get; } = Field("mapping", "Choose which column has the name of the company.");

    public static Error CompanyChosenTwice { get; } = Field("mapping", "Only one column can be the name of the company.");

    public static Error PersonNotChosen { get; } = Field(
        "mapping",
        "Choose which column has the name of the person. A job title, email, phone or LinkedIn of a person needs a name.");

    public static Error FileChanged { get; } = Error.Conflict(
        ErrorCodes.FileChanged,
        "This is not the file that was previewed. Preview it again before importing.");

    private static Error File(string message) => Field("file", message);

    private static Error Field(string field, string message) =>
        Error.Validation(new Dictionary<string, string[]> { [field] = [message] }, message);
}

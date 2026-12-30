using System.Security.Cryptography;
using System.Text;
using BragaDesk.Application.Common;
using BragaDesk.Application.Common.Messaging;
using BragaDesk.Application.Common.Results;
using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Enums;
using FluentValidation;
using MediatR;

namespace BragaDesk.Application.Features.Import;

// ---- What is in the file ----------------------------------------------------------------------------------------

/// <summary>The sheets and columns of a file, with a guess for what each column becomes. Saves nothing.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
[ManagerOnly("import a list")]
public sealed record InspectImportFileQuery(ImportFile? File, string? Sheet) : IRequest<Result<ImportFileInfo>>;

public sealed class InspectImportFileQueryHandler(ISpreadsheetReader reader, AccountLimits limits) : IRequestHandler<InspectImportFileQuery, Result<ImportFileInfo>>
{
    private const int ExampleMaxLength = 80;

    public Task<Result<ImportFileInfo>> Handle(InspectImportFileQuery request, CancellationToken cancellationToken) =>
        Task.FromResult(Inspect(request.File, ImportCleaning.Text(request.Sheet)));

    private Result<ImportFileInfo> Inspect(ImportFile? file, string? sheetName)
    {
        IReadOnlyList<string> sheets = [];
        var format = ParsedImport.Check(file);
        if (format.IsFailure)
        {
            return format.Error!;
        }

        if (format.Value == SpreadsheetFormat.Xlsx)
        {
            var names = reader.SheetNames(file!.Content);
            if (names.IsFailure)
            {
                return names.Error!;
            }

            sheets = names.Value;
            sheetName ??= sheets.FirstOrDefault(s => string.Equals(s.Trim(), CompanySheetMapper.AllSheet, StringComparison.OrdinalIgnoreCase)) ?? sheets.FirstOrDefault();
        }

        var read = ParsedImport.ReadSheet(file!, format.Value, sheetName, reader, limits.ImportRows);
        if (read.IsFailure)
        {
            return read.Error!;
        }

        var sheet = read.Value;
        var header = sheet.Rows.Count > 0 ? sheet.Rows[0].Cells : [];
        var examples = header.Select((_, i) => sheet.Rows.Skip(1).Select(r => ImportCleaning.Text(r.Cells.ElementAtOrDefault(i))).FirstOrDefault(v => v is not null)).ToList();
        var suggested = ImportColumns.Suggest(header, examples);
        var columns = header
            .Select((name, i) => new ImportColumn(i, ImportColumns.Label(name, i), Short(examples[i]), suggested[i]))
            .Where(c => ImportColumns.Header(header[c.Index]) is not null || c.Example is not null)
            .ToList();
        return new ImportFileInfo(sheets, sheet.Name, Math.Max(0, sheet.Rows.Count - 1), columns);
    }

    private static string? Short(string? example) =>
        ImportColumns.Header(example) is { Length: > ExampleMaxLength } text ? text[..ExampleMaxLength].TrimEnd() + "…" : ImportColumns.Header(example);
}

// ---- Preview ----------------------------------------------------------------------------------------------------

/// <summary>Says what importing the file would do, row by row. Saves nothing.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
[ManagerOnly("import a list")]
public sealed record PreviewCompanyImportQuery(ImportFile? File, ImportChoices Choices) : IRequest<Result<CompanyImportReport>>;

public sealed class PreviewCompanyImportQueryValidator : AbstractValidator<PreviewCompanyImportQuery>
{
    public PreviewCompanyImportQueryValidator() => RuleFor(q => q.Choices.ExtraTag).OptionalText(TagRules.MaxLength).OverridePropertyName("extraTag");
}

public sealed class PreviewCompanyImportQueryHandler(ISpreadsheetReader reader, ICompanyImportStore store, AccountLimits limits)
    : IRequestHandler<PreviewCompanyImportQuery, Result<CompanyImportReport>>
{
    public async Task<Result<CompanyImportReport>> Handle(PreviewCompanyImportQuery request, CancellationToken cancellationToken)
    {
        var parsed = ParsedImport.From(request.File, request.Choices, expectedHash: null, reader, limits.ImportRows);
        if (parsed.IsFailure)
        {
            return parsed.Error!;
        }

        var plan = CompanyImportPlanner.Plan(parsed.Value.Rows, await store.GetExistingAsync(cancellationToken));
        return parsed.Value.Report(plan);
    }
}

// ---- Confirm ----------------------------------------------------------------------------------------------------

/// <summary>
/// Imports the previewed file: everything is worked out again from the file and the current data, then saved in one
/// transaction (all or nothing). 409 <c>file_changed</c> when the file is not the previewed one. Error rows are left
/// out and reported.
/// </summary>
[RequiresModule(AccountModules.CustomerManagement)]
[ManagerOnly("import a list")]
public sealed record ConfirmCompanyImportCommand(ImportFile? File, ImportChoices Choices, string? FileHash)
    : IRequest<Result<CompanyImportReport>>, IMutatingCommand;

public sealed class ConfirmCompanyImportCommandValidator : AbstractValidator<ConfirmCompanyImportCommand>
{
    public ConfirmCompanyImportCommandValidator()
    {
        RuleFor(c => c.Choices.ExtraTag).OptionalText(TagRules.MaxLength).OverridePropertyName("extraTag");
        RuleFor(c => c.FileHash).RequiredText(SHA256.HashSizeInBytes * 2);
    }
}

public sealed class ConfirmCompanyImportCommandHandler(
    ITenantContext tenant,
    ISpreadsheetReader reader,
    ICompanyImportStore store,
    IClock clock,
    AccountLimits limits) : IRequestHandler<ConfirmCompanyImportCommand, Result<CompanyImportReport>>
{
    public async Task<Result<CompanyImportReport>> Handle(ConfirmCompanyImportCommand request, CancellationToken cancellationToken)
    {
        if (tenant.AccountId is not { } accountId)
        {
            return CrmErrors.NoAccount;
        }

        var parsed = ParsedImport.From(request.File, request.Choices, request.FileHash!.Trim(), reader, limits.ImportRows);
        if (parsed.IsFailure)
        {
            return parsed.Error!;
        }

        var result = await store.RunExclusiveAsync<CompanyImportReport>(
            accountId,
            async () =>
            {
                var plan = CompanyImportPlanner.Plan(parsed.Value.Rows, await store.GetExistingAsync(cancellationToken));
                var (companies, people, notes) = Build(accountId, plan.ToCreate, clock.UtcNow);
                await store.SaveAsync(companies, people, notes, cancellationToken);
                return parsed.Value.Report(plan) with { ImportedUtc = companies.Count > 0 ? companies[0].CreatedUtc : null };
            },
            cancellationToken);

        if (result.IsSuccess)
        {
            await store.RefreshStatisticsAsync();
        }

        return result;
    }

    private static (List<Company>, List<Person>, List<Activity>) Build(Guid accountId, IEnumerable<CompanyDraft> drafts, DateTime utcNow)
    {
        var companies = new List<Company>();
        var people = new List<Person>();
        var notes = new List<Activity>();

        foreach (var draft in drafts)
        {
            var company = Company.Create(accountId, draft.Name, RelationshipStatus.Lead, Source.Import);
            company.UpdateDetails(draft.Website, draft.Phone, draft.Email, draft.Industry, draft.City, draft.State, Source.Import);
            company.SetZipCode(draft.ZipCode);
            company.SetTags(draft.Tags);
            companies.Add(company);

            foreach (var (item, index) in draft.People.Select((p, i) => (p, i)))
            {
                var person = Person.Create(accountId, item.Name, company.Id, RelationshipStatus.Lead, Source.Import);
                person.UpdateDetails(item.Name, item.Title, item.Email, item.Phone, item.LinkedInUrl, Source.Import);
                person.SetTags(item.Tags);
                if (index == 0)
                {
                    person.MakePrimaryContact();
                }

                people.Add(person);
            }

            if (draft.Note is { } note)
            {
                notes.Add(Activity.CreateImportNote(accountId, utcNow, note, company.Id));
            }
        }

        return (companies, people, notes);
    }
}

// ---- The rows with errors, to fix and import again ----------------------------------------------------------------

/// <summary>A .csv with the rows that have errors, as they are in the file, and what to fix in a last column. Saves nothing.</summary>
[RequiresModule(AccountModules.CustomerManagement)]
[ManagerOnly("import a list")]
public sealed record GetImportErrorsQuery(ImportFile? File, ImportChoices Choices) : IRequest<Result<CsvFile>>;

public sealed class GetImportErrorsQueryHandler(ISpreadsheetReader reader, AccountLimits limits) : IRequestHandler<GetImportErrorsQuery, Result<CsvFile>>
{
    public Task<Result<CsvFile>> Handle(GetImportErrorsQuery request, CancellationToken cancellationToken)
    {
        var parsed = ParsedImport.From(request.File, request.Choices, expectedHash: null, reader, limits.ImportRows);
        return Task.FromResult(parsed.IsFailure ? parsed.Error! : Csv(request.File!.Name, parsed.Value));
    }

    private static Result<CsvFile> Csv(string fileName, ParsedImport import)
    {
        // Without the column this file got the last time, if it is such a file.
        var columns = Enumerable.Range(0, import.Header.Count)
            .Where(i => !string.Equals(ImportColumns.Header(import.Header[i]), ImportColumns.WhatToFix, StringComparison.OrdinalIgnoreCase))
            .Where(i => ImportColumns.Header(import.Header[i]) is not null || import.Cells.Any(r => ImportCleaning.Text(r.Cells.ElementAtOrDefault(i)) is not null))
            .ToList();

        var csv = new StringBuilder();
        void Line(IEnumerable<string?> cells) => csv.AppendJoin(',', cells.Select(Cell)).Append("\r\n");

        Line(columns.Select(i => ImportColumns.Label(import.Header[i], i)).Append(ImportColumns.WhatToFix));
        foreach (var (row, mapped) in import.Cells.Zip(import.Rows).Where(r => r.Second.Draft is null))
        {
            Line(columns.Select(i => row.Cells.ElementAtOrDefault(i)).Append(string.Join(' ', mapped.Problems)));
        }

        // With the mark that tells Excel it is UTF-8, so that "Núñez" stays "Núñez".
        return new CsvFile($"{Path.GetFileNameWithoutExtension(fileName)}-to-fix.csv", [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(csv.ToString())]);
    }

    // A value like "=1+1" would run as a formula in Excel. The space in front stops that, and an import drops it again.
    private static string Cell(string? value)
    {
        var text = value ?? string.Empty;
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t')
        {
            text = " " + text;
        }

        return text.AsSpan().ContainsAny("\",\r\n") || text.StartsWith(' ') ? $"\"{text.Replace("\"", "\"\"")}\"" : text;
    }
}

// ---- Shared -----------------------------------------------------------------------------------------------------

/// <summary>A checked and mapped file, before it is compared with the account's data. <paramref name="Cells"/> are the same rows as <paramref name="Rows"/>, as they came.</summary>
internal sealed record ParsedImport(
    string FileHash, string? Sheet, IReadOnlyList<string> IgnoredColumns, IReadOnlyList<MappedRow> Rows, IReadOnlyList<string?> Header, IReadOnlyList<SpreadsheetRow> Cells)
{
    public CompanyImportReport Report(CompanyImportPlan plan) => new(FileHash, Sheet, IgnoredColumns, plan.Totals, plan.Rows);

    public static Result<ParsedImport> From(ImportFile? file, ImportChoices choices, string? expectedHash, ISpreadsheetReader reader, int maxRows)
    {
        var format = Check(file);
        if (format.IsFailure)
        {
            return format.Error!;
        }

        var hash = Convert.ToHexStringLower(SHA256.HashData(file!.Content));
        if (expectedHash is not null && !string.Equals(hash, expectedHash, StringComparison.OrdinalIgnoreCase))
        {
            return ImportErrors.FileChanged;
        }

        var mapping = ImportMapping.Parse(choices.Mapping);
        if (mapping.IsFailure)
        {
            return mapping.Error!;
        }

        var read = ReadSheet(file, format.Value, ImportCleaning.Text(choices.Sheet), reader, maxRows);
        if (read.IsFailure)
        {
            return read.Error!;
        }

        var sheet = read.Value;
        var header = sheet.Rows.Count > 0 ? sheet.Rows[0].Cells : [];
        if (mapping.Value is { } chosen && ImportMapping.Problem(chosen, header) is { } problem)
        {
            return problem;
        }

        var mapper = new CompanySheetMapper(header, mapping.Value);
        if (!mapper.HasCompanyColumn)
        {
            return ImportErrors.NoCompanyColumn;
        }

        if (sheet.Rows.Count - 1 > maxRows)
        {
            return ImportErrors.TooManyRows(maxRows);
        }

        var cells = sheet.Rows.Skip(1).ToList();
        var rows = cells.Select(r => mapper.Map(r, ImportCleaning.Text(choices.ExtraTag))).ToList();
        return new ParsedImport(hash, sheet.Name, mapper.IgnoredColumns, rows, header, cells);
    }

    /// <summary>There is a file, of a type we read, and not too large.</summary>
    public static Result<SpreadsheetFormat> Check(ImportFile? file)
    {
        if (file is null || file.Length == 0)
        {
            return ImportErrors.Missing;
        }

        SpreadsheetFormat? format = Path.GetExtension(file.Name).ToLowerInvariant() switch
        {
            ".xlsx" => SpreadsheetFormat.Xlsx,
            ".csv" => SpreadsheetFormat.Csv,
            _ => null,
        };

        return format is not { } known ? ImportErrors.WrongType
            : file.Length > ImportLimits.MaxFileBytes ? ImportErrors.TooLarge
            : known;
    }

    /// <summary>The named sheet, or the one that has always been read when there is no name.</summary>
    public static Result<SpreadsheetSheet> ReadSheet(ImportFile file, SpreadsheetFormat format, string? name, ISpreadsheetReader reader, int maxRows)
    {
        // One row for the header and one more to notice a file over the limit.
        var read = reader.Read(file.Content, format, name ?? CompanySheetMapper.AllSheet, maxRows + 2);
        return read.IsSuccess && format == SpreadsheetFormat.Xlsx && name is not null && !string.Equals(read.Value.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase)
            ? ImportErrors.NoSuchSheet
            : read;
    }
}

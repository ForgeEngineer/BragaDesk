namespace BragaDesk.Application.Features.Import;

/// <summary>What an import will do: one result per row, and the drafts to create.</summary>
public sealed record CompanyImportPlan(IReadOnlyList<ImportRowResult> Rows, IReadOnlyList<CompanyDraft> ToCreate)
{
    public ImportTotals Totals => new(
        ToCreate.Count,
        ToCreate.Sum(d => d.People.Count),
        Rows.Count(r => r.Action == ImportRowAction.Skip),
        Rows.Count(r => r.Action == ImportRowAction.Error));
}

/// <summary>
/// Decides create, skip or error for each row. A row is a duplicate when its website (normalized) or its name matches
/// a company of the account, deleted ones included, or an earlier row. A duplicate is skipped whole. Pure.
/// </summary>
public static class CompanyImportPlanner
{
    public static CompanyImportPlan Plan(IEnumerable<MappedRow> rows, IEnumerable<ExistingCompany> existing)
    {
        // Live companies first: when a live and a deleted one both match, the live one is the reason given.
        var known = new Matches();
        foreach (var company in existing.OrderBy(c => c.IsDeleted))
        {
            known.Add(company.Name, company.Website, company.IsDeleted
                ? new Match(ImportReasons.PreviouslyDeleted, "This company was deleted earlier. Importing doesn't bring it back.")
                : new Match(ImportReasons.AlreadyExists, "This company is already in your list. Nothing was changed."));
        }

        var seen = new Matches();
        var results = new List<ImportRowResult>();
        var toCreate = new List<CompanyDraft>();
        foreach (var row in rows)
        {
            if (row.Draft is not { } draft)
            {
                results.Add(new ImportRowResult(
                    row.Number, row.Company, ImportRowAction.Error, 0, ImportReasons.InvalidRow, string.Join(' ', row.Problems)));
                continue;
            }

            var match = known.Find(draft) ?? seen.Find(draft);

            // A skipped row counts as seen too: a later row with the same website or name is the same company.
            seen.Add(draft.Name, draft.Website, new Match(ImportReasons.DuplicateInFile, $"Same company as row {row.Number}."));

            if (match is not null)
            {
                results.Add(new ImportRowResult(row.Number, draft.Name, ImportRowAction.Skip, 0, match.Reason, match.Message));
                continue;
            }

            toCreate.Add(draft);
            results.Add(new ImportRowResult(row.Number, draft.Name, ImportRowAction.Create, draft.People.Count, null, null));
        }

        return new CompanyImportPlan(results, toCreate);
    }

    private sealed record Match(string Reason, string Message);

    // The first company added under a website or name wins.
    private sealed class Matches
    {
        private readonly Dictionary<string, Match> _byWebsite = new(StringComparer.Ordinal);
        private readonly Dictionary<string, Match> _byName = new(StringComparer.Ordinal);

        public void Add(string name, string? website, Match match)
        {
            if (ImportCleaning.WebsiteKey(website) is { } key)
            {
                _byWebsite.TryAdd(key, match);
            }

            _byName.TryAdd(ImportCleaning.NameKey(name), match);
        }

        public Match? Find(CompanyDraft draft) =>
            ImportCleaning.WebsiteKey(draft.Website) is { } key && _byWebsite.TryGetValue(key, out var byWebsite)
                ? byWebsite
                : _byName.GetValueOrDefault(ImportCleaning.NameKey(draft.Name));
    }
}

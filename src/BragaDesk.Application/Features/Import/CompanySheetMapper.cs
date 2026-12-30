using BragaDesk.Application.Common.Validation;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Common;
using BragaDesk.Domain.Entities;
using BragaDesk.Domain.Places;

namespace BragaDesk.Application.Features.Import;

/// <summary>A mapped row: a draft, or the problems that make it an error row.</summary>
public sealed record MappedRow(int Number, string? Company, CompanyDraft? Draft, IReadOnlyList<string> Problems);

/// <summary>
/// Maps the rows of a sheet to companies with people and a note (CLAUDE.md §1.8). Pure: text in, drafts out. Without a
/// mapping, columns are found by header name, any case, any order, and unknown ones are left out. With one, every column
/// becomes what was chosen for it; a column of the known format that keeps its own meaning also keeps its own rule.
/// </summary>
public sealed class CompanySheetMapper
{
    /// <summary>The sheet that holds every row; the other sheets of the workbook repeat its rows.</summary>
    public const string AllSheet = "All";

    private const int LabelMaxLength = 60;

    /// <summary>Columns of the known format, by name.</summary>
    private readonly Dictionary<string, int> _known = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The company's own fields, tags and note lines, in the order of the file.</summary>
    private readonly ILookup<ImportField, Column> _columns;

    private readonly List<PersonColumns> _people;

    public CompanySheetMapper(IReadOnlyList<string?> header, IReadOnlyDictionary<int, ImportField>? mapping = null)
    {
        var ignored = new List<string>();
        var columns = new List<Column>();
        for (var i = 0; i < header.Count; i++)
        {
            var name = ImportColumns.Header(header[i]);
            var known = ImportColumns.KnownField(name);
            var field = mapping is null ? known ?? ImportField.DontImport : mapping.GetValueOrDefault(i, ImportField.DontImport);

            if (field != ImportField.DontImport && known == field && _known.TryAdd(name!, i))
            {
                columns.Add(new Column(i, name!, field, IsKnown: true));
            }
            else if (field != ImportField.DontImport && mapping is not null)
            {
                columns.Add(new Column(i, ImportColumns.Label(header[i], i), field, IsKnown: false));
            }
            else if (name is not null)
            {
                ignored.Add(name);
            }
        }

        IgnoredColumns = ignored;
        _columns = columns.ToLookup(c => c.Field);
        _people = PersonColumns.From(columns);
    }

    public IReadOnlyList<string> IgnoredColumns { get; }

    public bool HasCompanyColumn => _columns.Contains(ImportField.Company);

    public MappedRow Map(SpreadsheetRow row, string? extraTag)
    {
        string? At(int i) => i < row.Cells.Count ? ImportCleaning.Text(row.Cells[i]) : null;
        string? Cell(string column) => _known.TryGetValue(column, out var i) ? At(i) : null;

        var problems = new List<string>();
        var leftOver = new List<NoteLine>();

        string? Fit(string label, string? value, int maxLength)
        {
            if (value?.Length > maxLength)
            {
                problems.Add($"{label} is longer than {maxLength} characters.");
            }

            return value;
        }

        // The first column with a value counts. Another value goes into the note, so nothing is lost.
        (string Label, string? Value) First(IEnumerable<Column> columns, string label)
        {
            string? value = null;
            foreach (var column in columns)
            {
                if (At(column.Index) is not { } found)
                {
                    continue;
                }

                if (value is null)
                {
                    (label, value) = (column.Label, found);
                }
                else if (!column.IsKnown && !string.Equals(value, found, StringComparison.OrdinalIgnoreCase))
                {
                    leftOver.Add(Line(column, found));
                }
            }

            return (label, value);
        }

        string? Field(ImportField field, string label, int maxLength, Func<string?, string?>? clean = null)
        {
            var (name, value) = First(_columns[field], label);
            return Fit(name, clean is null ? value : clean(value), maxLength);
        }

        string? Email(string label, string? value)
        {
            if (Fit(label, value, FieldLengths.Email) is { } email && !ValidationRules.IsPlausibleEmail(email))
            {
                problems.Add($"{label} is not a valid email address.");
            }

            return value;
        }

        var name = Fit(ImportColumns.Company, First(_columns[ImportField.Company], ImportColumns.Company).Value, Company.NameMaxLength);
        if (name is null)
        {
            problems.Add("Company is empty.");
        }

        var (emailLabel, emailValue) = First(_columns[ImportField.Email], "Email");
        var email = Email(emailLabel, emailValue);

        List<string?> tags = [Fit("Segment", ImportCleaning.SegmentTag(Cell("Segment")), TagRules.MaxLength)];
        foreach (var column in _columns[ImportField.Tag].Where(c => !c.IsKnown))
        {
            tags.AddRange(ImportCleaning.Tags(At(column.Index)).Select(t => Fit(column.Label, t, TagRules.MaxLength)));
        }

        tags.Add(extraTag);
        if (tags.OfType<string>().Select(t => t.Trim().ToLowerInvariant()).Distinct().Count() > TagRules.MaxCount)
        {
            problems.Add($"There are more than {TagRules.MaxCount} tags.");
        }

        var website = Field(ImportField.Website, "Website", FieldLengths.Url, ImportCleaning.Website);
        var phone = Field(ImportField.Phone, "Phone", FieldLengths.Phone, ImportCleaning.Phone);
        var industry = Field(ImportField.Industry, "Industry", FieldLengths.ShortText);
        var city = Field(ImportField.City, "City", FieldLengths.ShortText);
        var state = Field(ImportField.State, "State", Company.StateMaxLength);

        var zipCode = Field(ImportField.ZipCode, "ZIP code", ZipCodes.MaxLength, ZipCodes.FromSpreadsheet);

        var draft = new CompanyDraft(name ?? string.Empty, website, phone, email, industry, city, state, tags.OfType<string>().ToArray(), People(), Note(), zipCode);
        return new MappedRow(row.Number, name, problems.Count == 0 ? draft : null, problems);

        // Person 1-3 in order (one without a name is not a person), then the contact when it is someone else, then the others.
        List<PersonDraft> People()
        {
            string[] personTags = ImportCleaning.ConfidenceTag(Cell("People confidence")) is { } tag ? [tag] : [];
            var people = new List<PersonDraft>();
            foreach (var columns in _people)
            {
                if (ImportCleaning.Text(string.Join(' ', columns.Names.Select(c => At(c.Index)).OfType<string>())) is not { } person)
                {
                    leftOver.AddRange(columns.Details.Where(c => !c.IsKnown).SelectMany(c => At(c.Index) is { } lost ? new[] { Line(c, lost) } : []));
                    continue;
                }

                var same = columns.IsNumbered ? -1 : people.FindIndex(p => ImportCleaning.SameName(p.Name, person));
                var found = same < 0
                    ? new PersonDraft(Fit(columns.Names[0].Label, person, Person.NameMaxLength)!, null, null, personTags)
                    : people[same];

                // The name twice, as in "Person 1 Name" and "Contact name", is one person. The known format never took the second title.
                string? Detail(ImportField field, string? have, Func<string, string?, string?> check)
                {
                    var (label, value) = First(columns.Details.Where(c => c.Field == field && (same < 0 || !c.IsKnown)), string.Empty);
                    if (have is not null && value is not null && !string.Equals(have, value, StringComparison.OrdinalIgnoreCase))
                    {
                        leftOver.Add(new NoteLine(label, value, ShortenOrder: 0));
                    }

                    return have ?? check(label, value);
                }

                found = found with { Title = Detail(ImportField.PersonTitle, found.Title, (label, v) => Fit(label, v, FieldLengths.Title)) };
                found = found with { LinkedInUrl = Detail(ImportField.LinkedIn, found.LinkedInUrl, (label, v) => Fit(label, v, FieldLengths.Url)) };
                found = found with { Email = Detail(ImportField.PersonEmail, found.Email, Email) };
                found = found with { Phone = Detail(ImportField.PersonPhone, found.Phone, (label, v) => Fit(label, ImportCleaning.Phone(v), FieldLengths.Phone)) };

                if (same < 0)
                {
                    people.Add(found);
                }
                else
                {
                    people[same] = found;
                }
            }

            return people;
        }

        // After the people: what found no place there is in it too.
        string? Note() => ImportCleaning.Note(
        [
            new NoteLine("Why contact", Cell("Why contact"), ShortenOrder: 6),
            new NoteLine("Approx size", Cell("Approx size"), ShortenOrder: 5),
            new NoteLine("Contact page URL", Cell("Contact page URL"), ShortenOrder: 3),
            new NoteLine("Source URL", Cell("Source URL"), ShortenOrder: 2),
            new NoteLine("People source URLs", Cell("People source URLs"), ShortenOrder: 1),
            new NoteLine("Date added", Cell("Date added"), ShortenOrder: 4),
            .. _columns[ImportField.Note].Where(c => !c.IsKnown).Select(c => Line(c, At(c.Index))),
            .. leftOver,
        ]);
    }

    private static NoteLine Line(Column column, string? value) =>
        new(column.Label.Length > LabelMaxLength ? column.Label[..LabelMaxLength].TrimEnd() : column.Label, value, ShortenOrder: 0);

    /// <param name="IsKnown">A column of the known format, used as that format means it.</param>
    private sealed record Column(int Index, string Label, ImportField Field, bool IsKnown);

    /// <summary>The columns that make one person.</summary>
    private sealed class PersonColumns
    {
        /// <summary>One, or a first and a last name.</summary>
        public List<Column> Names { get; } = [];

        public List<Column> Details { get; } = [];

        /// <summary>"Person 1" to "Person 3" of the known format: two of them with one name have always been two people.</summary>
        public bool IsNumbered { get; private init; }

        private int? Number { get; init; }

        public static List<PersonColumns> From(IReadOnlyList<Column> columns)
        {
            var people = new List<PersonColumns>();

            // The known format first, in its own order wherever the columns are.
            Column? Find(string name) => columns.FirstOrDefault(c => c.IsKnown && string.Equals(c.Label, name, StringComparison.OrdinalIgnoreCase));
            void AddKnown(PersonColumns person, string name, params string[] details)
            {
                if (Find(name) is { } column)
                {
                    person.Names.Add(column with { Label = name });
                    foreach (var detail in details)
                    {
                        if (Find(detail) is { } found)
                        {
                            person.Details.Add(found with { Label = detail });
                        }
                    }

                    people.Add(person);
                }
            }

            for (var n = 1; n <= ImportColumns.PeoplePerRow; n++)
            {
                AddKnown(new PersonColumns { IsNumbered = true, Number = n }, $"Person {n} Name", $"Person {n} Title", $"Person {n} LinkedIn URL", $"Person {n} LinkedIn");
            }

            AddKnown(new PersonColumns(), "Contact name", "Contact role");

            // "Contact role" next to a column "Owner": without its own name column it belongs to that person.
            var used = people.SelectMany(p => p.Names.Concat(p.Details)).Select(c => c.Index).ToHashSet();
            var others = columns.Where(c => !c.IsKnown).ToList();
            if (others.Exists(c => c.Field == ImportField.PersonName))
            {
                others = columns.Where(c => !used.Contains(c.Index)).Select(c => c with { IsKnown = false }).ToList();
            }

            foreach (var column in others.Where(c => c.Field == ImportField.PersonName))
            {
                var number = ImportColumns.Number(column.Label);
                var (first, last) = (ImportColumns.IsFirstName(column.Label), ImportColumns.IsLastName(column.Label));

                // A last name belongs to the first name before it, and the other way round.
                var half = people.FindLast(p => p.Number == number && p.Names is [{ IsKnown: false } other]
                                                && (last && ImportColumns.IsFirstName(other.Label) || first && ImportColumns.IsLastName(other.Label)));
                if (half is not null)
                {
                    half.Names.Insert(first ? 0 : 1, column);
                    continue;
                }

                var person = new PersonColumns { Number = number };
                person.Names.Add(column);
                people.Add(person);
            }

            // Their title, email and phone: by the number in the name, else the person before the column, else the first one.
            foreach (var column in others.Where(c => c.Field is ImportField.PersonTitle or ImportField.PersonEmail or ImportField.PersonPhone or ImportField.LinkedIn))
            {
                var person = (ImportColumns.Number(column.Label) is { } number ? people.Find(p => p.Number == number) : null)
                             ?? people.Where(p => p.Names[0].Index < column.Index).MaxBy(p => p.Names[0].Index)
                             ?? people.MinBy(p => p.Names[0].Index);
                person?.Details.Add(column);
            }

            return people;
        }
    }
}

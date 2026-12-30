using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BragaDesk.Application.Common.Results;

namespace BragaDesk.Application.Features.Import;

/// <summary>What a column of the file becomes. Sent as an integer.</summary>
public enum ImportField
{
    Company = 1,
    Website = 2,
    City = 3,
    State = 4,
    Industry = 5,
    Email = 6,
    Phone = 7,
    PersonName = 8,
    PersonTitle = 9,
    PersonEmail = 10,
    PersonPhone = 11,
    LinkedIn = 12,
    Tag = 13,
    Note = 14,
    DontImport = 15,
    ZipCode = 16,
}

/// <summary>The columns the import knows by name, and a guess for the others. Pure.</summary>
public static partial class ImportColumns
{
    public const string Company = "Company";

    public const string WhatToFix = "What to fix";

    public const int PeoplePerRow = 3;

    /// <summary>
    /// The import's own format (CLAUDE.md §1.8). Several of these have a rule of their own, such as "People confidence";
    /// it applies as long as the column keeps the meaning given here.
    /// </summary>
    private static readonly Dictionary<string, ImportField> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        [Company] = ImportField.Company,
        ["Website"] = ImportField.Website,
        ["City"] = ImportField.City,
        ["State"] = ImportField.State,
        ["ZIP"] = ImportField.ZipCode,
        ["ZIP code"] = ImportField.ZipCode,
        ["Industry"] = ImportField.Industry,
        ["Email"] = ImportField.Email,
        ["Phone"] = ImportField.Phone,
        ["Segment"] = ImportField.Tag,
        ["People confidence"] = ImportField.Tag,
        ["Contact name"] = ImportField.PersonName,
        ["Contact role"] = ImportField.PersonTitle,
        ["Why contact"] = ImportField.Note,
        ["Approx size"] = ImportField.Note,
        ["Contact page URL"] = ImportField.Note,
        ["Source URL"] = ImportField.Note,
        ["People source URLs"] = ImportField.Note,
        ["Date added"] = ImportField.Note,
    };

    /// <summary>Other names people give their columns, compared without case, accents, punctuation and numbers.</summary>
    private static readonly Dictionary<string, ImportField> Names = Invert(new()
    {
        [ImportField.Company] =
            "company name|business|business name|name of business|name of company|organization|organisation|organization name|firm|firm name|account name|"
            + "legal name|trade name|dba|employer|shop name|store name|empresa|negocio|compania|nombre de la empresa|nombre del negocio|razon social",
        [ImportField.Website] =
            "web site|web|site|url|homepage|home page|web page|web address|website url|website address|company website|company url|domain|sitio web|pagina web",
        [ImportField.City] = "town|city town|company city|billing city|mailing city|business city|ciudad|municipio",
        [ImportField.State] = "st|province|state province|company state|billing state|mailing state|business state|estado|provincia",
        [ImportField.ZipCode] =
            "zip|zip code|zipcode|zip postal code|postal code|postalcode|postcode|post code|company zip|company zip code|billing zip|billing zip code|"
            + "mailing zip|mailing zip code|business zip|business zip code|codigo postal",
        [ImportField.Industry] = "sector|business type|type of business|line of business|trade|category|what they do|industria|giro|rubro",
        [ImportField.Email] =
            "e mail|mail|email address|e mail address|company email|business email|office email|main email|correo|correo electronico",
        [ImportField.Phone] =
            "phone number|telephone|telephone number|tel|office phone|business phone|company phone|main phone|work phone|telefono",
        [ImportField.PersonName] =
            "contact|contact person|person|person name|primary contact|main contact|point of contact|full name|contact full name|owner|owner name|"
            + "decision maker|first name|last name|given name|surname|family name|contact first name|contact last name|contacto|nombre del contacto|apellido|apellidos|"
            + "first|last|firstname|lastname|fname|lname|forename",
        [ImportField.PersonTitle] = "title|job title|job|position|role|contact title|contact position|person title|puesto|cargo",
        [ImportField.PersonEmail] = "contact email|contact e mail|contact email address|person email|personal email|owner email|direct email|correo del contacto",
        [ImportField.PersonPhone] =
            "contact phone|contact phone number|contact mobile|contact cell|person phone|owner phone|direct phone|direct line|mobile|mobile phone|"
            + "mobile number|cell|cell phone|cellphone|cell number|celular|movil|telefono del contacto",
        [ImportField.LinkedIn] = "linkedin|linkedin url|linked in|linkedin profile|linkedin address|contact linkedin|person linkedin",
        [ImportField.Tag] = "tag|tags|label|labels|group|type|customer type|etiqueta|etiquetas",
        [ImportField.Note] =
            "note|notes|comment|comments|remarks|memo|description|details|address|street|street address|mailing address|"
            + "country|fax|company linkedin|notas|comentarios|direccion",
    });

    /// <summary>Names that are the company only when no better column is there. Otherwise they are a person.</summary>
    private static readonly HashSet<string> CompanyOrPerson =
        ["customer", "customer name", "client", "client name", "lead", "lead name", "account", "shop", "store", "name", "cliente", "nombre del cliente", "nombre"];

    static ImportColumns()
    {
        for (var n = 1; n <= PeoplePerRow; n++)
        {
            Known[$"Person {n} Name"] = ImportField.PersonName;
            Known[$"Person {n} Title"] = ImportField.PersonTitle;
            Known[$"Person {n} LinkedIn URL"] = ImportField.LinkedIn;
            Known[$"Person {n} LinkedIn"] = ImportField.LinkedIn;
        }
    }

    /// <summary>What the import has always made of a column with this name. Null when it doesn't know it.</summary>
    public static ImportField? KnownField(string? header) => header is not null && Known.TryGetValue(header, out var field) ? field : null;

    /// <summary>Trimmed, with single spaces. Null when there is no name.</summary>
    public static string? Header(string? raw) => ImportCleaning.Text(raw) is { } text ? Spaces().Replace(text, " ") : null;

    /// <summary>The name to show, also for a column without one: "Column C".</summary>
    public static string Label(string? raw, int index)
    {
        if (Header(raw) is { } header)
        {
            return header;
        }

        var letters = string.Empty;
        for (var i = index + 1; i > 0; i = (i - 1) / 26)
        {
            letters = (char)('A' + ((i - 1) % 26)) + letters;
        }

        return $"Column {letters}";
    }

    /// <summary>A guess for every column. The person who imports sees it and can change it.</summary>
    /// <param name="examples">The first value of each column, to tell an email address from "Email sent: yes".</param>
    public static ImportField[] Suggest(IReadOnlyList<string?> header, IReadOnlyList<string?> examples)
    {
        var fields = new ImportField[header.Count];
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unsure = new List<int>();
        for (var i = 0; i < header.Count; i++)
        {
            var name = Header(header[i]);
            if (KnownField(name) is { } known)
            {
                // A second column with the very same name has always been left out.
                fields[i] = taken.Add(name!) ? known : ImportField.DontImport;
                continue;
            }

            var key = Key(name);
            fields[i] = Names.TryGetValue(key, out var field) ? field : KnownField(key) ?? ByWord(key, i < examples.Count ? examples[i] : null);
            if (CompanyOrPerson.Contains(key))
            {
                unsure.Add(i);
            }
        }

        // One company column: the format's own, else the first clear one, else the first that may be one.
        var company = Array.FindIndex(fields, f => f == ImportField.Company);
        if (Array.FindIndex(header.ToArray(), h => string.Equals(Header(h), Company, StringComparison.OrdinalIgnoreCase)) is >= 0 and var own)
        {
            company = own;
        }

        if (company < 0 && unsure.Count > 0)
        {
            company = unsure[0];
        }

        foreach (var i in unsure.Where(i => i != company))
        {
            fields[i] = fields.Contains(ImportField.PersonName) ? ImportField.Note : ImportField.PersonName;
        }

        var once = new HashSet<ImportField>();
        var people = fields.Contains(ImportField.PersonName);
        for (var i = 0; i < fields.Length; i++)
        {
            fields[i] = fields[i] switch
            {
                _ when i == company => ImportField.Company,
                ImportField.Company => ImportField.Note,

                // Nobody to give it to: the company gets it.
                ImportField.PersonEmail when !people => ImportField.Email,
                ImportField.PersonPhone when !people => ImportField.Phone,
                ImportField.PersonTitle or ImportField.LinkedIn when !people && KnownField(Header(header[i])) is null => ImportField.Note,
                var field => field,
            };

            // A second phone number is not lost: it goes into the note.
            if (fields[i] is ImportField.Website or ImportField.City or ImportField.State or ImportField.ZipCode or ImportField.Industry or ImportField.Email or ImportField.Phone
                && !once.Add(fields[i]))
            {
                fields[i] = ImportField.Note;
            }
        }

        return fields;
    }

    /// <summary>"Contact 2 E-mail" → 2. Null without a number from 1 to 9.</summary>
    internal static int? Number(string? header) => NumberInName().Match(header ?? string.Empty) is { Success: true } m ? int.Parse(m.Value, CultureInfo.InvariantCulture) : null;

    internal static bool IsFirstName(string? header) => Has(header, "first", "firstname", "fname", "given", "forename", "nombre");

    internal static bool IsLastName(string? header) => Has(header, "last", "lastname", "lname", "surname", "family", "apellido", "apellidos");

    private static bool Has(string? header, params string[] any) => Key(header).Split(' ').Intersect(any).Any();

    private static ImportField ByWord(string key, string? example)
    {
        var words = key.Split(' ');
        bool Has(params string[] any) => words.Intersect(any).Any();
        var person = Has("contact", "person", "owner", "personal", "direct", "mobile", "cell", "contacto");

        return Has("linkedin") ? ImportField.LinkedIn
            : Has("email", "mail", "correo") && example?.Contains('@') == true ? person ? ImportField.PersonEmail : ImportField.Email
            : Has("phone", "telephone", "mobile", "cell", "telefono", "celular") && example?.Count(char.IsAsciiDigit) >= 7 ? person ? ImportField.PersonPhone : ImportField.Phone
            : Has("website", "homepage") ? ImportField.Website
            : Has("note", "notes", "comment", "comments") ? ImportField.Note
            : ImportField.DontImport;
    }

    // "CompanyName", "E-Mail 2" and "Teléfono" → "company name", "e mail" and "telefono".
    private static string Key(string? header)
    {
        var spaced = CamelCase().Replace(header ?? string.Empty, "$1 $2").Normalize(NormalizationForm.FormD);
        var plain = new string(spaced
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            .Select(c => char.IsLetter(c) ? char.ToLowerInvariant(c) : ' ')
            .ToArray());
        return Spaces().Replace(plain, " ").Trim().Replace("linked in", "linkedin", StringComparison.Ordinal);
    }

    private static Dictionary<string, ImportField> Invert(Dictionary<ImportField, string> names) =>
        names.SelectMany(n => n.Value.Split('|').Select(name => (name, n.Key))).ToDictionary(n => n.name, n => n.Key, StringComparer.Ordinal);

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    [GeneratedRegex(@"(\p{Ll})(\p{Lu}\p{Ll})")]
    private static partial Regex CamelCase();

    [GeneratedRegex(@"(?<![0-9])[1-9](?![0-9])")]
    private static partial Regex NumberInName();
}

/// <summary>What the person chose for each column: <c>{"0":1,"3":14}</c>, from the column's place (0 = first) to an <see cref="ImportField"/>.</summary>
public static class ImportMapping
{
    /// <summary>Null when nothing was chosen: the file is then read by its column names, as always.</summary>
    public static Result<IReadOnlyDictionary<int, ImportField>?> Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Result<IReadOnlyDictionary<int, ImportField>?>.Success(null);
        }

        try
        {
            var chosen = JsonSerializer.Deserialize<Dictionary<int, ImportField>>(json);
            return chosen is not null && chosen.All(c => c.Key >= 0 && Enum.IsDefined(c.Value))
                ? Result<IReadOnlyDictionary<int, ImportField>?>.Success(chosen)
                : ImportErrors.WrongMapping;
        }
        catch (JsonException)
        {
            return ImportErrors.WrongMapping;
        }
    }

    /// <summary>Null when it can be used for a file with these columns.</summary>
    public static Error? Problem(IReadOnlyDictionary<int, ImportField> mapping, IReadOnlyList<string?> header)
    {
        if (mapping.Keys.Any(i => i >= header.Count))
        {
            return ImportErrors.WrongMapping;
        }

        return mapping.Values.Count(f => f == ImportField.Company) switch
        {
            0 => ImportErrors.CompanyNotChosen,
            > 1 => ImportErrors.CompanyChosenTwice,
            _ when !mapping.Values.Contains(ImportField.PersonName) && mapping.Any(NeedsPerson) => ImportErrors.PersonNotChosen,
            _ => null,
        };

        // "Person 1 Title" without a name has always been left out quietly.
        bool NeedsPerson(KeyValuePair<int, ImportField> chosen) =>
            chosen.Value is ImportField.PersonTitle or ImportField.PersonEmail or ImportField.PersonPhone or ImportField.LinkedIn
            && ImportColumns.KnownField(ImportColumns.Header(header[chosen.Key])) != chosen.Value;
    }
}

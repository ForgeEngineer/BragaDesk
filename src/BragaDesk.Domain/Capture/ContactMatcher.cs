using System.Globalization;
using System.Text;

namespace BragaDesk.Domain.Capture;

/// <summary>Someone in the account who may be the one the text is about. A company alone has no person.</summary>
public sealed record ContactOption(Guid? PersonId, Guid? CompanyId, string? PersonName, string? CompanyName, bool DoNotContact);

public enum ContactState
{
    /// <summary>One clear match (or the contact was already chosen).</summary>
    Found = 1,

    /// <summary>More than one could be meant: the person chooses.</summary>
    Choose = 2,

    /// <summary>Nobody by that name: offer to create it.</summary>
    New = 3,

    /// <summary>The text names nobody.</summary>
    Missing = 4,
}

/// <param name="Options">Found: exactly the one. Otherwise everyone who could be meant.</param>
/// <param name="NewPersonName">The name to create, as written.</param>
/// <param name="NewCompanyName">The company to create, as written. Null when <paramref name="NewInCompany"/> is an existing one.</param>
/// <param name="NewInCompany">The existing company the new person would belong to.</param>
public sealed record ContactMatch(
    ContactState State, IReadOnlyList<ContactOption> Options, string? NewPersonName, string? NewCompanyName, ContactOption? NewInCompany = null);

/// <summary>
/// Finds who a text is about among the account's own contacts, by name. Never by the AI, and never a guess: only one clear
/// match is used. A name matches when all its words are whole words of the stored name ("Mike" is "Mike Johnson", not "Mikel").
/// </summary>
public static class ContactMatcher
{
    private static readonly HashSet<string> CompanyEndings =
        ["inc", "incorporated", "llc", "llp", "ltd", "limited", "co", "company", "corp", "corporation", "pllc", "pa", "pc", "the"];

    private static readonly HashSet<string> PersonTitles = ["mr", "mrs", "ms", "miss", "dr"];

    /// <param name="people">The account's people, each with their company's name.</param>
    /// <param name="companies">The account's companies (no person).</param>
    public static ContactMatch Find(string? personName, string? companyName, IReadOnlyList<ContactOption> people, IReadOnlyList<ContactOption> companies)
    {
        personName = Blank(personName);
        companyName = Blank(companyName);
        if (personName is null && companyName is null)
        {
            return new ContactMatch(ContactState.Missing, [], null, null);
        }

        var companyHits = companyName is null ? [] : Match(companyName, companies, c => c.CompanyName, CompanyEndings);
        if (personName is null)
        {
            return companyHits.Count switch
            {
                1 => new ContactMatch(ContactState.Found, companyHits, null, null),
                0 => new ContactMatch(ContactState.New, [], null, companyName),
                _ => new ContactMatch(ContactState.Choose, companyHits, null, companyName),
            };
        }

        var personHits = Match(personName, people, p => p.PersonName, PersonTitles);
        if (companyName is null)
        {
            // "Talked to Acme": a company may be written where a person's name was expected.
            var asCompany = Match(personName, companies, c => c.CompanyName, CompanyEndings);
            var all = personHits.Concat(asCompany).ToList();
            return all.Count switch
            {
                1 => new ContactMatch(ContactState.Found, all, null, null),
                0 => new ContactMatch(ContactState.New, [], personName, null),
                _ => new ContactMatch(ContactState.Choose, all, personName, null),
            };
        }

        var there = personHits.Where(p => companyHits.Any(c => c.CompanyId == p.CompanyId)).ToList();
        if (there.Count == 1)
        {
            return new ContactMatch(ContactState.Found, there, null, null);
        }

        if (there.Count > 1)
        {
            return new ContactMatch(ContactState.Choose, there, personName, companyHits.Count == 1 ? null : companyName, companyHits.Count == 1 ? companyHits[0] : null);
        }

        // Nobody by that name at that company. The same name elsewhere is offered, never taken.
        if (companyHits.Count == 1)
        {
            return new ContactMatch(personHits.Count == 0 ? ContactState.New : ContactState.Choose, personHits, personName, null, companyHits[0]);
        }

        var options = personHits.Concat(companyHits).ToList();
        return new ContactMatch(options.Count == 0 ? ContactState.New : ContactState.Choose, options, personName, companyName);
    }

    /// <summary>Whether the name could be this company's: used to notice a text about somebody else.</summary>
    public static bool IsCompany(string name, string companyName) => Matches(Words(name, CompanyEndings), Words(companyName, CompanyEndings));

    private static List<ContactOption> Match(string name, IReadOnlyList<ContactOption> all, Func<ContactOption, string?> nameOf, HashSet<string> skip)
    {
        var words = Words(name, skip);
        if (words.Count == 0)
        {
            return [];
        }

        var hits = all.Where(o => nameOf(o) is { } stored && Matches(words, Words(stored, skip))).ToList();

        // A full name (two words or more) that one contact has exactly is that contact, even when a longer name also holds it.
        var exact = words.Count > 1 ? hits.Where(o => Words(nameOf(o)!, skip).SequenceEqual(words)).ToList() : [];
        return exact.Count == 1 ? exact : hits;
    }

    private static bool Matches(List<string> words, List<string> stored) => words.Count > 0 && words.All(stored.Contains);

    private static string? Blank(string? name) => string.IsNullOrWhiteSpace(name) ? null : name.Trim();

    // Lower case, no accents or punctuation; "O'Brien's" is "obrien", "A.B.C." is "abc".
    private static List<string> Words(string name, HashSet<string> skip)
    {
        var text = new StringBuilder();
        var folded = name.Replace('’', '\'').ToLowerInvariant().Normalize(NormalizationForm.FormD);
        for (var i = 0; i < folded.Length; i++)
        {
            var c = folded[i];
            if (c == '\'' && i + 1 < folded.Length && folded[i + 1] == 's' && (i + 2 == folded.Length || !char.IsLetterOrDigit(folded[i + 2])))
            {
                i++;
            }
            else if (char.IsLetterOrDigit(c))
            {
                text.Append(c);
            }
            else if (c is not ('\'' or '.') && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                text.Append(' ');
            }
        }

        var words = text.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        var kept = words.Where(w => !skip.Contains(w)).ToList();
        return kept.Count > 0 ? kept : words;
    }
}

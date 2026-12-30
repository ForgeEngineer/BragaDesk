using System.Text;
using BragaDesk.Domain.Capture;

namespace BragaDesk.Domain.Places;

/// <summary>Makes the usual spellings of a city or a state the same: "Mt. Holly" and "MOUNT HOLLY", "NC" and "North Carolina".</summary>
public static class PlaceNames
{
    private static readonly Dictionary<string, string> Short = new(StringComparer.Ordinal)
    {
        ["st"] = "saint", ["ste"] = "sainte", ["mt"] = "mount", ["ft"] = "fort", ["pt"] = "point", ["hts"] = "heights", ["spgs"] = "springs",
    };

    private static readonly Dictionary<string, string> Directions = new(StringComparer.Ordinal)
    {
        ["n"] = "north", ["s"] = "south", ["e"] = "east", ["w"] = "west",
    };

    private static readonly Dictionary<string, string> States = StateNames();

    /// <summary>What two spellings of one city have in common. Empty for a name without letters.</summary>
    public static string CityKey(string? name)
    {
        var plain = new StringBuilder();
        foreach (var c in Accents.Remove(name ?? string.Empty))
        {
            // An apostrophe joins ("O'Fallon"), anything else separates.
            if (c is '\'' or '\u2019' or '\u02BB' or '`')
            {
                continue;
            }

            plain.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }

        var words = plain.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            words[i] = Short.GetValueOrDefault(words[i])
                ?? (i == 0 && words.Length > 1 ? Directions.GetValueOrDefault(words[i]) : null)
                ?? words[i];
        }

        return string.Concat(words);
    }

    /// <summary>The two letters of a state, a territory or DC. Null when it is none.</summary>
    public static string? StateCode(string? state) => States.GetValueOrDefault(CityKey(state));

    private static Dictionary<string, string> StateNames()
    {
        const string all =
            "AL Alabama|AK Alaska|AZ Arizona|AR Arkansas|CA California|CO Colorado|CT Connecticut|DE Delaware|DC District of Columbia|FL Florida|"
            + "GA Georgia|HI Hawaii|ID Idaho|IL Illinois|IN Indiana|IA Iowa|KS Kansas|KY Kentucky|LA Louisiana|ME Maine|MD Maryland|"
            + "MA Massachusetts|MI Michigan|MN Minnesota|MS Mississippi|MO Missouri|MT Montana|NE Nebraska|NV Nevada|NH New Hampshire|"
            + "NJ New Jersey|NM New Mexico|NY New York|NC North Carolina|ND North Dakota|OH Ohio|OK Oklahoma|OR Oregon|PA Pennsylvania|"
            + "RI Rhode Island|SC South Carolina|SD South Dakota|TN Tennessee|TX Texas|UT Utah|VT Vermont|VA Virginia|WA Washington|"
            + "WV West Virginia|WI Wisconsin|WY Wyoming|PR Puerto Rico|GU Guam|VI Virgin Islands|AS American Samoa|MP Northern Mariana Islands";
        var states = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var state in all.Split('|'))
        {
            var code = state[..2];
            states[CityKey(state[3..])] = code;

            // "NC" and "N.C.", which reads as two words. "MT" is written out like a city's, so both ways are in.
            states[code.ToLowerInvariant()] = code;
            states[CityKey(code)] = code;
            states[CityKey($"{code[0]}.{code[1]}.")] = code;
        }

        return states;
    }
}

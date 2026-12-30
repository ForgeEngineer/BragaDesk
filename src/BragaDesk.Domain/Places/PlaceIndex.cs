namespace BragaDesk.Domain.Places;

/// <param name="SquareMiles">Of land. Of two places with one name side by side, the larger one is meant.</param>
public sealed record Place(string State, string Name, GeoPoint Position, double SquareMiles = 0);

public enum PlaceAnswer
{
    Found = 1,

    /// <summary>It isn't written as a ZIP code, nor as a city and a state.</summary>
    NotReadable = 2,

    Unknown = 3,

    /// <summary>One state has several places with that name, far from each other. Only a ZIP code tells which.</summary>
    Several = 4,
}

public readonly record struct StartingPoint(PlaceAnswer Answer, GeoPoint? Position = null);

/// <summary>
/// Where the cities and ZIP codes are. Pure: it is told the places. It never guesses: what isn't found exactly, apart from the
/// usual spellings, has no position.
/// </summary>
public sealed class PlaceIndex
{
    /// <summary>Two places with one name that are nearer than this are taken for one, for example a town and the land around it.</summary>
    public const double SameAreaMiles = 10;

    private readonly Dictionary<(string State, string City), GeoPoint?> _cities;
    private readonly Dictionary<string, GeoPoint> _zipCodes;

    public PlaceIndex(IEnumerable<Place> places, IEnumerable<KeyValuePair<string, GeoPoint>> zipCodes)
    {
        _cities = places.GroupBy(p => (p.State, PlaceNames.CityKey(p.Name))).ToDictionary(g => g.Key, OnePosition);
        _zipCodes = new Dictionary<string, GeoPoint>(zipCodes, StringComparer.Ordinal);
    }

    /// <summary>By the ZIP code when it is known, otherwise by city and state. Null when neither says where it is.</summary>
    public GeoPoint? Find(string? zipCode, string? city, string? state) =>
        ZipCodes.FiveDigits(zipCode) is { } zip && _zipCodes.TryGetValue(zip, out var byZip) ? byZip : FindCity(city, state).Position;

    /// <summary>"28202", "Charlotte, NC", "Charlotte NC" or "Charlotte, North Carolina 28202".</summary>
    public StartingPoint FindStart(string? text)
    {
        var words = (text ?? string.Empty).Replace(',', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0)
        {
            return new(PlaceAnswer.NotReadable);
        }

        var rest = text!.Trim();
        if (ZipCodes.FiveDigits(words[^1]) is { } zip)
        {
            if (_zipCodes.TryGetValue(zip, out var position))
            {
                return new(PlaceAnswer.Found, position);
            }

            rest = rest[..rest.LastIndexOf(words[^1], StringComparison.Ordinal)].TrimEnd(' ', ',');
            if (rest.Length == 0)
            {
                return new(PlaceAnswer.Unknown);
            }
        }

        // A state's whole name only counts after a comma: "Lake Washington" is no city called Lake.
        var comma = rest.LastIndexOf(',');
        var split = comma >= 0 ? comma : rest.LastIndexOf(' ');
        if (split <= 0 || rest[(split + 1)..] is not { } state || PlaceNames.StateCode(state) is null || (comma < 0 && state.Count(char.IsLetter) != 2))
        {
            return new(PlaceAnswer.NotReadable);
        }

        return FindCity(rest[..split], state);
    }

    private StartingPoint FindCity(string? city, string? state)
    {
        if (PlaceNames.StateCode(state) is not { } code || PlaceNames.CityKey(city) is not { Length: > 0 } key)
        {
            return new(PlaceAnswer.NotReadable);
        }

        return !_cities.TryGetValue((code, key), out var position) ? new(PlaceAnswer.Unknown)
            : position is null ? new(PlaceAnswer.Several)
            : new(PlaceAnswer.Found, position);
    }

    private static GeoPoint? OnePosition(IEnumerable<Place> named)
    {
        var bySize = named.OrderByDescending(p => p.SquareMiles).ToList();
        return bySize.TrueForAll(p => p.Position.MilesTo(bySize[0].Position) <= SameAreaMiles) ? bySize[0].Position : null;
    }
}

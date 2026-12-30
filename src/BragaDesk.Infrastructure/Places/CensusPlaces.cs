using System.Globalization;
using System.Text;
using BragaDesk.Application.Features.Demo;
using BragaDesk.Application.Interfaces;
using BragaDesk.Domain.Places;
using BragaDesk.Infrastructure.Demo;

namespace BragaDesk.Infrastructure.Places;

/// <summary>
/// The places and ZIP codes of the US Census Bureau, from the two files made by <c>tools/places.ps1</c>. Read once, the first
/// time a distance is needed.
/// </summary>
public sealed class CensusPlaces(DemoMode demo) : IPlaces
{
    private readonly Lazy<PlaceIndex> _index = new(() => new PlaceIndex(
        demo.IsOn ? ReadPlaces().Concat(DemoStoryFile.Story.Places.Select(p => new Place(DemoStory.State, p.Name, new GeoPoint(p.Latitude, p.Longitude)))) : ReadPlaces(),
        ReadZipCodes()));

    public GeoPoint? Find(string? zipCode, string? city, string? state) => _index.Value.Find(zipCode, city, state);

    public StartingPoint FindStart(string? text) => _index.Value.FindStart(text);

    private static IEnumerable<Place> ReadPlaces() =>
        Lines("us-places.txt").Select(p => new Place(p[0], p[1], new GeoPoint(Number(p[2]), Number(p[3])), Number(p[4])));

    private static IEnumerable<KeyValuePair<string, GeoPoint>> ReadZipCodes() =>
        Lines("us-zip-codes.txt").Select(z => KeyValuePair.Create(z[0], new GeoPoint(Number(z[1]), Number(z[2]))));

    private static IEnumerable<string[]> Lines(string file)
    {
        var resource = $"BragaDesk.Infrastructure.SeedData.{file}";
        using var stream = typeof(CensusPlaces).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Embedded resource {resource} not found.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        while (reader.ReadLine() is { } line)
        {
            if (line.Length > 0 && line[0] != '#')
            {
                yield return line.Split('|');
            }
        }
    }

    private static double Number(string value) => double.Parse(value, CultureInfo.InvariantCulture);
}

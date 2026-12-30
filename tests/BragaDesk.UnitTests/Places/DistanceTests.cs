using BragaDesk.Application.Features.Demo;
using BragaDesk.Domain.Places;
using BragaDesk.Infrastructure.Demo;
using BragaDesk.Infrastructure.Places;

namespace BragaDesk.UnitTests.Places;

/// <summary>Distances with the real place files that come with the app.</summary>
public sealed class DistanceTests
{
    private static readonly CensusPlaces Places = new(DemoMode.Off);

    /// <summary>
    /// Source: C. A. Whitten, "Air-line Distances Between Cities in the United States", U.S. Coast and Geodetic Survey, Special
    /// Publication No. 238 (1947), pages 4 and 12, read from the scanned pages at library.oarcloud.noaa.gov. It measures from the
    /// main street corner of each city. The Census Bureau gives a point in the middle of its area, which today is larger than it
    /// was then: hence 3 miles or 1.5 percent, whichever is more.
    /// </summary>
    [Theory]
    [InlineData("Flint", "MI", "Ann Arbor", "MI", 51)]
    [InlineData("Greenville", "SC", "Asheville", "NC", 52)]
    [InlineData("Hickory", "NC", "Asheville", "NC", 69)]
    [InlineData("Hartford", "CT", "Albany", "NY", 82)]
    [InlineData("Grand Rapids", "MI", "Ann Arbor", "MI", 109)]
    [InlineData("Greensboro", "NC", "Asheville", "NC", 159)]
    [InlineData("Jacksonville", "FL", "Albany", "GA", 171)]
    [InlineData("Hartford", "CT", "Atlantic City", "NJ", 190)]
    [InlineData("Lansing", "MI", "Akron", "OH", 194)]
    [InlineData("Indianapolis", "IN", "Akron", "OH", 261)]
    [InlineData("Greensboro", "NC", "Atlanta", "GA", 306)]
    [InlineData("Las Vegas", "NV", "Albuquerque", "NM", 484)]
    [InlineData("Kansas City", "MO", "Albuquerque", "NM", 720)]
    [InlineData("Fort Worth", "TX", "Atlanta", "GA", 752)]
    [InlineData("Houston", "TX", "Albuquerque", "NM", 754)]
    [InlineData("Green Bay", "WI", "Atlanta", "GA", 767)]
    [InlineData("Great Falls", "MT", "Amarillo", "TX", 979)]
    [InlineData("El Paso", "TX", "Atlanta", "GA", 1291)]
    [InlineData("Key West", "FL", "Albany", "NY", 1329)]
    [InlineData("Fresno", "CA", "Atlanta", "GA", 2001)]
    public void The_distance_between_two_cities_is_the_published_one(string city, string state, string otherCity, string otherState, int published)
    {
        var miles = At(null, city, state).MilesTo(At(null, otherCity, otherState));
        var tolerance = Math.Max(3, published * 0.015);
        Assert.InRange(miles, published - tolerance, published + tolerance);
        Assert.Equal(miles, At(null, otherCity, otherState).MilesTo(At(null, city, state)), 9);
    }

    [Fact]
    public void The_same_city_is_no_distance_away() => Assert.Equal(0, At(null, "Charlotte", "NC").MilesTo(At(null, "CHARLOTTE", "north carolina")), 9);

    [Theory]
    [InlineData("Mt Holly", "NC", "Mount Holly", "North Carolina")]
    [InlineData("  mt.  HOLLY ", " n.c. ", "Mount Holly", "NC")]
    [InlineData("St. Louis", "MO", "Saint Louis", "Missouri")]
    [InlineData("St Paul", "mn", "SAINT PAUL", "Minnesota")]
    [InlineData("Ft. Worth", "TX", "Fort Worth", "TX")]
    [InlineData("N. Charleston", "SC", "North Charleston", "S.C.")]
    [InlineData("Winston Salem", "NC", "Winston-Salem", "NC")]
    [InlineData("OFallon", "MO", "O'Fallon", "MO")]
    [InlineData("La Canada Flintridge", "CA", "La Cañada Flintridge", "CA")]
    [InlineData("Butte", "MT", "Butte-Silver Bow", "Montana")]
    [InlineData("Boise", "ID", "Boise City", "ID")]
    [InlineData("Nashville", "TN", "Nashville-Davidson", "TN")]
    [InlineData("New York City", "NY", "New York", "New York")]
    [InlineData("Washington", "D.C.", "Washington", "District of Columbia")]
    public void The_usual_spellings_are_one_place(string city, string state, string otherCity, string otherState) =>
        Assert.Equal(At(null, city, state), At(null, otherCity, otherState));

    [Theory]
    [InlineData("Charlotte", null)]
    [InlineData("Charlotte", "")]
    [InlineData("Charlotte", "XX")]
    [InlineData("Charlotte", "Ontario")]
    [InlineData("Charlote", "NC")] // a typing mistake is not corrected: it could be another place
    [InlineData("Anytown", "NC")]
    [InlineData(null, "NC")]
    [InlineData("-", "NC")]
    [InlineData("Fairview", "NC")] // two of them, a hundred miles apart
    public void What_is_not_certain_has_no_place(string? city, string? state) => Assert.Null(Places.Find(null, city, state));

    [Fact]
    public void The_ZIP_code_alone_is_enough()
    {
        var boston = At(null, "Boston", "MA");
        Assert.InRange(At("02134", null, null).MilesTo(boston), 0.1, 10);
        Assert.Equal(At("02134", null, null), At("02134-1000", null, null));
        Assert.Equal(At("02134", null, null), At("021341000", null, null));
    }

    [Fact]
    public void A_ZIP_code_counts_more_than_the_city_and_an_unknown_one_leaves_it_to_the_city()
    {
        // They disagree: the ZIP code is in Boston.
        Assert.Equal(At("02134", null, null), At("02134", "Charlotte", "NC"));

        // 00000 is no ZIP code, and neither is what doesn't look like one.
        Assert.Equal(At(null, "Charlotte", "NC"), At("00000", "Charlotte", "NC"));
        Assert.Equal(At(null, "Charlotte", "NC"), At("2820", "Charlotte", "NC"));
        Assert.Null(Places.Find("00000", null, null));
        Assert.Null(Places.Find("00000", "Anytown", "NC"));
    }

    [Theory]
    [InlineData("Charlotte, NC")]
    [InlineData("charlotte nc")]
    [InlineData("Charlotte, North Carolina")]
    [InlineData("Charlotte , N.C.")]
    [InlineData("Charlotte, NC 00000")]
    public void A_starting_place_can_be_a_city_and_state(string text) =>
        Assert.Equal(new StartingPoint(PlaceAnswer.Found, At(null, "Charlotte", "NC")), Places.FindStart(text));

    [Fact]
    public void A_starting_place_can_be_a_ZIP_code()
    {
        foreach (var text in new[] { "28001", " 28001-1234 ", "Raleigh, NC 28001", "Charlotte, NC, 28001" })
        {
            Assert.Equal(new StartingPoint(PlaceAnswer.Found, At("28001", null, null)), Places.FindStart(text));
        }
    }

    [Theory]
    [InlineData(null, PlaceAnswer.NotReadable)]
    [InlineData("", PlaceAnswer.NotReadable)]
    [InlineData("Charlotte", PlaceAnswer.NotReadable)]
    [InlineData("NC", PlaceAnswer.NotReadable)]
    [InlineData(", NC", PlaceAnswer.NotReadable)]
    [InlineData("Lake Washington", PlaceAnswer.NotReadable)] // not a city called Lake
    [InlineData("00000", PlaceAnswer.Unknown)]
    [InlineData("Anytown, NC", PlaceAnswer.Unknown)]
    [InlineData("Fairview, NC", PlaceAnswer.Several)]
    public void A_starting_place_that_is_not_certain_says_why(string? text, PlaceAnswer expected) =>
        Assert.Equal(new StartingPoint(expected), Places.FindStart(text));

    [Fact]
    public void Of_two_neighbors_with_one_name_the_larger_is_meant_and_of_two_far_apart_none()
    {
        var index = new PlaceIndex(
            [
                new("NC", "Oakmere", new(35.0, -80.0), 1), new("NC", "Oakmere", new(35.05, -80.0), 9),
                new("NC", "Birchwick", new(35.0, -80.0), 1), new("NC", "Birchwick", new(36.0, -80.0), 9),
            ],
            []);
        Assert.Equal(new GeoPoint(35.05, -80.0), index.Find(null, "Oakmere", "NC"));
        Assert.Null(index.Find(null, "Birchwick", "NC"));
    }

    [Theory]
    [InlineData(" 28202 ", "28202")]
    [InlineData("02134", "02134")]
    [InlineData("28202-1234", "28202-1234")]
    [InlineData("28202 1234", "28202-1234")]
    [InlineData("021341234", "02134-1234")]
    [InlineData("K1A 0B1", "K1A 0B1")]
    [InlineData("  ", null)]
    public void ZIP_codes_keep_their_zeros_and_their_four_digits(string typed, string? kept) => Assert.Equal(kept, ZipCodes.Clean(typed));

    [Theory]
    [InlineData("2134", "02134")]
    [InlineData("601", "00601")]
    [InlineData("21341234", "02134-1234")]
    [InlineData("2134-1234", "02134-1234")]
    [InlineData("28202", "28202")]
    [InlineData(null, null)]
    public void The_zeros_that_Excel_drops_come_back(string? cell, string? kept) => Assert.Equal(kept, ZipCodes.FromSpreadsheet(cell));

    [Fact]
    public void The_invented_towns_of_the_demo_are_found_only_in_the_demo_and_are_on_no_map()
    {
        var demo = new CensusPlaces(new DemoMode(true, 1));
        foreach (var town in DemoStoryFile.Story.Places)
        {
            Assert.Null(Places.Find(null, town.Name, DemoStory.State));
            Assert.Equal(new GeoPoint(town.Latitude, town.Longitude), demo.Find(null, town.Name, DemoStory.State));
        }

        Assert.All(DemoStoryFile.Story.Companies, c => Assert.NotNull(demo.Find(null, c.City, DemoStory.State)));
        Assert.Equal(PlaceAnswer.Found, demo.FindStart(DemoStoryFile.Story.Account.StartsFrom).Answer);
        Assert.Equal(Places.Find(null, "Charlotte", "NC"), demo.Find(null, "Charlotte", "NC"));
    }

    private static GeoPoint At(string? zip, string? city, string? state)
    {
        var found = Places.Find(zip, city, state);
        Assert.True(found is not null, $"{zip} {city} {state} was not found.");
        return found.Value;
    }
}

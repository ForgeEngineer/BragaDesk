using BragaDesk.Application.Features.Import;
using BragaDesk.Domain.Entities;

namespace BragaDesk.UnitTests.Application.Import;

public sealed class ImportCleaningTests
{
    [Theory]
    [InlineData("704-555-0111")]
    [InlineData("(704) 555-0111")]
    [InlineData("+17045550111")]
    [InlineData("7045550111")]
    [InlineData("1-704-555-0111")]
    [InlineData("+1 (704) 555.0111")]
    [InlineData("  704 555 0111 ")]
    public void Us_phones_are_stored_in_one_format(string raw) =>
        Assert.Equal("704-555-0111", ImportCleaning.Phone(raw));

    [Theory]
    [InlineData("+44 20 7946 0958")]
    [InlineData("+7045550111")]            // "+" and 10 digits: another country's number, not a US one
    [InlineData("704-555-0111 x12")]
    [InlineData("555-0111")]
    [InlineData("104-555-0111")]           // no US area code starts with 1
    [InlineData("call the front desk")]
    public void Other_phones_stay_as_they_came(string raw) => Assert.Equal(raw, ImportCleaning.Phone(raw));

    [Fact]
    public void Blank_values_become_null()
    {
        Assert.Null(ImportCleaning.Phone("  "));
        Assert.Null(ImportCleaning.Website(null));
        Assert.Null(ImportCleaning.Website("?gclid=1"));
        Assert.Null(ImportCleaning.WebsiteKey("https://"));
        Assert.Null(ImportCleaning.SegmentTag(" "));
        Assert.Null(ImportCleaning.ConfidenceTag(null));
    }

    [Theory]
    [InlineData("https://acme.example/?gclid=abc&utm_source=x", "https://acme.example/")]
    [InlineData("https://acme.example/home#top", "https://acme.example/home")]
    [InlineData("https://acme.example#a?b", "https://acme.example")]
    [InlineData(" acme.example ", "acme.example")]
    public void Website_loses_its_query_string_and_fragment(string raw, string expected) =>
        Assert.Equal(expected, ImportCleaning.Website(raw));

    [Theory]
    [InlineData("https://www.acme.example/")]
    [InlineData("http://acme.example")]
    [InlineData("HTTPS://ACME.example/?utm=1")]
    [InlineData("www.acme.example")]
    [InlineData("acme.example//")]
    public void Website_variants_share_one_key(string raw) => Assert.Equal("acme.example", ImportCleaning.WebsiteKey(raw));

    [Fact]
    public void Website_key_keeps_the_path() =>
        Assert.NotEqual(ImportCleaning.WebsiteKey("social.example/acme"), ImportCleaning.WebsiteKey("social.example/zenith"));

    [Theory]
    [InlineData("2-East", "east")]
    [InlineData("10 - Otter Lane", "otter lane")]
    [InlineData("3. Moss & Pebble", "moss & pebble")]
    [InlineData("Lantern Row", "lantern row")]
    [InlineData("24/7 services", "24/7 services")]
    public void Segment_becomes_a_tag_without_its_number(string raw, string expected) =>
        Assert.Equal(expected, ImportCleaning.SegmentTag(raw));

    [Theory]
    [InlineData("High", "confidence-high")]
    [InlineData(" medium ", "confidence-medium")]
    [InlineData("LOW - name only", "confidence-low")]
    [InlineData("highly unsure", null)]
    [InlineData("unknown", null)]
    public void Confidence_becomes_one_of_three_tags(string raw, string? expected) =>
        Assert.Equal(expected, ImportCleaning.ConfidenceTag(raw));

    [Theory]
    [InlineData("Rod (Rodrick) Pennywhistle", "ROD RODRICK PENNYWHISTLE", true)]
    [InlineData("J.R. O'Neil", "j r oneil", true)]
    [InlineData("Ana Lima", "Ana Lim", false)]
    public void Names_compare_without_case_or_punctuation(string left, string right, bool same) =>
        Assert.Equal(same, ImportCleaning.SameName(left, right));

    [Fact]
    public void Note_has_one_labelled_line_per_filled_value()
    {
        var note = ImportCleaning.Note(
            [new NoteLine("Why contact", " Met at the fair ", 6), new NoteLine("Approx size", " ", 5), new NoteLine("Date added", "2026-12-15", 4)]);

        Assert.Equal("Why contact: Met at the fair\nDate added: 2026-12-15", note);
        Assert.Null(ImportCleaning.Note([new NoteLine("Why contact", null, 6)]));
    }

    [Fact]
    public void Long_note_shortens_people_sources_first_and_only_as_needed()
    {
        var why = new string('w', 1200);
        var urls = string.Join("; ", Enumerable.Range(0, 200).Select(i => $"https://news.example/{i:000}"));

        var note = Lines(why, urls, source: "https://directory.example/1");

        Assert.InRange(note.Length, Activity.SummaryMaxLength - 40, Activity.SummaryMaxLength);
        Assert.Contains($"Why contact: {why}\n", note);
        Assert.Contains("Source URL: https://directory.example/1\n", note);

        // Cut after a whole link, never in the middle of one.
        var sources = note.Split('\n').Single(l => l.StartsWith("People source URLs: ", StringComparison.Ordinal));
        Assert.Matches(@"https://news\.example/\d{3}…$", sources);
    }

    [Fact]
    public void Note_always_fits_even_when_every_value_is_huge()
    {
        var note = Lines(new string('w', 9000), new string('u', 9000), new string('s', 9000));

        Assert.InRange(note.Length, 1, Activity.SummaryMaxLength);
        Assert.StartsWith("Why contact: www", note);
        Assert.DoesNotContain("People source URLs", note);
    }

    [Fact]
    public void Shortening_never_leaves_half_an_emoji()
    {
        for (var max = 20; max < 30; max++)
        {
            var note = ImportCleaning.Note([new NoteLine("Why contact", string.Concat(Enumerable.Repeat("🙂", 50)), 1)], max)!;
            Assert.True(note.Length <= max);
            Assert.False(char.IsHighSurrogate(note[^2]), $"Half a character at length {max}.");
        }
    }

    private static string Lines(string why, string urls, string source) =>
        ImportCleaning.Note(
        [
            new NoteLine("Why contact", why, 6),
            new NoteLine("Source URL", source, 2),
            new NoteLine("People source URLs", urls, 1),
            new NoteLine("Date added", "2026-12-15", 4),
        ])!;
}

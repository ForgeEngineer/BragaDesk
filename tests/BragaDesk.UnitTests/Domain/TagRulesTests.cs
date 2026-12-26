using BragaDesk.Domain.Common;

namespace BragaDesk.UnitTests.Domain;

public sealed class TagRulesTests
{
    [Fact]
    public void Trims_lowercases_dedupes_and_drops_blanks_keeping_first_seen_order()
    {
        var tags = TagRules.Normalize(["  HVAC ", "", "Roofing", "  ", null, "hvac", "ROOFING", "Juniper County"]);

        Assert.Equal(["hvac", "roofing", "juniper county"], tags);
    }

    [Fact]
    public void Null_becomes_an_empty_list()
    {
        Assert.Empty(TagRules.Normalize(null));
    }

    [Fact]
    public void Accepts_a_tag_at_the_maximum_length_and_rejects_a_longer_one()
    {
        Assert.Single(TagRules.Normalize([new string('a', TagRules.MaxLength)]));
        Assert.Throws<DomainException>(() => TagRules.Normalize([new string('a', TagRules.MaxLength + 1)]));
    }

    [Fact]
    public void Length_is_checked_after_trimming()
    {
        var padded = "   " + new string('a', TagRules.MaxLength) + "   ";

        Assert.Single(TagRules.Normalize([padded]));
    }

    [Fact]
    public void Accepts_the_maximum_count_and_rejects_more()
    {
        var max = Enumerable.Range(1, TagRules.MaxCount).Select(i => $"t{i}").ToArray();

        Assert.Equal(TagRules.MaxCount, TagRules.Normalize(max).Count);
        Assert.Throws<DomainException>(() => TagRules.Normalize([.. max, "one-more"]));
    }

    [Fact]
    public void Count_is_checked_after_removing_duplicates()
    {
        var max = Enumerable.Range(1, TagRules.MaxCount).Select(i => $"t{i}").ToArray();

        Assert.Equal(TagRules.MaxCount, TagRules.Normalize([.. max, "T1", " t2 "]).Count);
    }

    [Fact]
    public void Tags_on_an_entity_are_replaced_not_merged()
    {
        var person = BragaDesk.Domain.Entities.Person.Create(Guid.CreateVersion7(), "Ana");

        person.SetTags(["a", "b"]);
        person.SetTags(["c"]);
        Assert.Equal(["c"], person.Tags);

        person.SetTags(null);
        Assert.Empty(person.Tags);
    }
}

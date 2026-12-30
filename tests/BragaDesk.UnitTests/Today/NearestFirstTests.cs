using BragaDesk.Domain.Today;

namespace BragaDesk.UnitTests.Today;

/// <summary>The distance is a fact the engine is told. It orders the new contacts and nothing else.</summary>
public sealed class NearestFirstTests
{
    [Fact]
    public void The_nearest_come_first_and_equals_and_unknown_ones_keep_their_order()
    {
        Guid[] ids = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
        double?[] miles = [null, 12.4, 3, 12.4, null];
        var facts = new TodayFacts(ids.Select((id, i) => new CompanyFact(id, $"C{i}", DistanceMiles: miles[i])).ToList(), [], [], [], [], []);

        Assert.Equal([ids[2], ids[1], ids[3], ids[0], ids[4]], TodayEngine.NearestFirst(ids, facts));
        Assert.Equal([ids[2], ids[3], ids[1]], TodayEngine.NearestFirst([ids[3], ids[1], ids[2]], facts));
        Assert.Empty(TodayEngine.NearestFirst([], facts));
    }

    [Fact]
    public void Distances_change_no_item_of_Today()
    {
        var scenario = new TodayScenario();
        foreach (var name in new[] { "Bo", "Al", "Cy" })
        {
            scenario.Task("Call", company: scenario.Company(name));
        }

        var facts = scenario.Facts;
        var near = facts with { Companies = facts.Companies.Select((c, i) => c with { DistanceMiles = 100 - i }).ToList() };
        Assert.Equal(
            TodayEngine.Build(TodayScenario.Today, scenario.Settings, facts).Select(i => i.Name),
            TodayEngine.Build(TodayScenario.Today, scenario.Settings, near).Select(i => i.Name));
    }
}

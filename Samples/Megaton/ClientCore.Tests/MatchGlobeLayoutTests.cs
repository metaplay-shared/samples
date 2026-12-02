using Game.Logic;
using Metaplay.Core;

namespace Game.ClientCore.Tests;

/// <summary>
/// Every client builds a match's layout on its own, so it must come out the same from the same match state.
/// </summary>
[TestFixture]
public class MatchGlobeLayoutTests
{
    static readonly EntityId[] Roster = { TestMatches.Nation(11), TestMatches.Nation(22), TestMatches.Nation(33), TestMatches.Nation(44) };

    static IReadOnlyList<(int Bloc, int[] Cities)> Assignment(MatchGlobeLayout layout, IEnumerable<EntityId> nations) =>
        nations.Select(nation => (layout.GetBlocId(nation), Enumerable.Range(0, MatchModel.CitiesPerNation).Select(city => layout.GetCityId(nation, city)).ToArray())).ToArray();

    [Test]
    public void TheSameMatchGetsTheSameLayout()
    {
        MatchGlobeLayout first  = MatchGlobeLayout.Build(TestMatches.Active(Roster), TestMatches.Topology);
        MatchGlobeLayout second = MatchGlobeLayout.Build(TestMatches.Active(Roster), TestMatches.Topology);

        Assert.That(Assignment(second, Roster), Is.EqualTo(Assignment(first, Roster)).AsCollection);
    }

    [Test]
    public void AnotherMatchOfTheSameNationsIsShuffledAgain()
    {
        // The match id is part of the shuffle's seed. Some pairs of matches still get the same layout by chance, so
        // this compares several matches and expects more than one layout among them.
        IEnumerable<string> layouts = Enumerable.Range(1, 8).Select(matchNumber =>
        {
            MatchModel match = TestMatches.Active(Roster);
            match.EntityId = EntityId.Create(EntityKindGame.Match, (ulong)matchNumber);
            return string.Join(",", Roster.Select(MatchGlobeLayout.Build(match, TestMatches.Topology).GetBlocId));
        });

        Assert.That(layouts.Distinct().Count(), Is.GreaterThan(1));
    }

    [Test]
    public void TheTerritoriesInPlayDoNotDependOnTheSeatingOrder()
    {
        // The shuffle's seed does not depend on the seating order, so the same nations play on the same territories.
        // Which nation gets which territory follows the seating order, so the territories are compared as a set.
        MatchGlobeLayout seated   = MatchGlobeLayout.Build(TestMatches.Active(Roster), TestMatches.Topology);
        MatchGlobeLayout reversed = MatchGlobeLayout.Build(TestMatches.Active(Roster.Reverse().ToArray()), TestMatches.Topology);

        Assert.That(Roster.Select(reversed.GetBlocId), Is.EquivalentTo(Roster.Select(seated.GetBlocId)));
    }

    [Test]
    public void EachNationGetsItsOwnTerritoryAndEveryCityResolvesBack()
    {
        MatchGlobeLayout layout = MatchGlobeLayout.Build(TestMatches.Active(Roster), TestMatches.Topology);

        Assert.That(Roster.Select(layout.GetBlocId), Is.Unique);
        foreach (EntityId nation in Roster)
        {
            WorldTopology.BlocInfo bloc = TestMatches.Topology.Blocs.Single(info => info.Id == layout.GetBlocId(nation));
            for (int city = 0; city < MatchModel.CitiesPerNation; city++)
            {
                int worldCityId = layout.GetCityId(nation, city);
                Assert.That(bloc.CityIds, Does.Contain(worldCityId), "a nation's cities are in its own territory");
                Assert.That(layout.TryResolveCity(worldCityId, out EntityId owner, out int index), Is.True);
                Assert.That((owner, index), Is.EqualTo((nation, city)));
            }
        }
    }
}

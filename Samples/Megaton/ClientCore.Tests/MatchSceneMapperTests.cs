using Game.Logic;
using Metaplay.Core;

namespace Game.ClientCore.Tests;

/// <summary>
/// The globe offers exactly the targets the launch action accepts: a reticle on a city the server would refuse, or
/// none on one it would accept, would mislead the player.
/// </summary>
[TestFixture]
public class MatchSceneMapperTests
{
    static readonly EntityId Self  = TestMatches.Nation(1);
    static readonly EntityId Rival = TestMatches.Nation(2);
    static readonly EntityId Dead  = TestMatches.Nation(3);

    static MatchModel ArmedMatch()
    {
        MatchModel match = TestMatches.Active(Self, Rival, Dead);
        match.Nations[Self].ReadyWarheads.Add(WarheadType.Mt10);
        match.Nations[Rival].Cities[2].Population = 0;   // a destroyed city
        foreach (CityState city in match.Nations[Dead].Cities)
            city.Population = 0;
        return match;
    }

    static SceneState Scene(MatchModel match, MatchGlobeLayout layout, WarheadType? armed) =>
        MatchSceneMapper.Build(match, layout, Self, currentTickFractional: 0, armed);

    [Test]
    public void TargetableCitiesAreTheOnesTheLaunchAccepts()
    {
        MatchModel match = ArmedMatch();
        MatchGlobeLayout layout = MatchGlobeLayout.Build(match, TestMatches.Topology);

        SceneState scene = Scene(match, layout, WarheadType.Mt10);

        Assert.That(scene.Cities, Has.Count.EqualTo(3 * MatchModel.CitiesPerNation));
        foreach (CityView city in scene.Cities)
        {
            Assert.That(layout.TryResolveCity(city.Id, out EntityId nation, out int index), Is.True);
            bool accepted = match.TryLaunch(Self, WarheadType.Mt10, nation, index, commit: false).IsSuccess;
            Assert.That(city.Targetable, Is.EqualTo(accepted), $"city {index} of {match.Nations[nation].Name}");
        }
        // Only the rival's surviving cities are targets. The player's own cities and the eliminated nation's are not.
        Assert.That(scene.Cities.Count(city => city.Targetable), Is.EqualTo(MatchModel.CitiesPerNation - 1));
    }

    [Test]
    public void NothingIsTargetableWithoutAnArmedWarheadThatIsReady()
    {
        MatchModel match = ArmedMatch();
        MatchGlobeLayout layout = MatchGlobeLayout.Build(match, TestMatches.Topology);

        Assert.That(Scene(match, layout, armed: null).Cities.Any(city => city.Targetable), Is.False, "nothing armed");
        Assert.That(Scene(match, layout, WarheadType.Mt100).Cities.Any(city => city.Targetable), Is.False, "armed but not ready");
    }

    [Test]
    public void AMissileFliesBetweenTheLayoutsCities()
    {
        MatchModel match = ArmedMatch();
        Assert.That(match.TryLaunch(Self, WarheadType.Mt10, Rival, 1, commit: true).IsSuccess, Is.True);
        MatchGlobeLayout layout = MatchGlobeLayout.Build(match, TestMatches.Topology);
        InFlightMissile launched = match.Missiles.Single();

        MissileView missile = Scene(match, layout, armed: null).Missiles.Single();

        Assert.That(missile.FromCityId, Is.EqualTo(layout.GetCityId(Self, launched.SourceCityIndex)));
        Assert.That(missile.ToCityId, Is.EqualTo(layout.GetCityId(Rival, 1)));
    }

    [Test]
    public void AMissileStillInFlightWhenTheRoundEndsIsNotDrawn()
    {
        // The match resolves no impacts after the round ends, so the renderer would fly the missile to a detonation
        // that never happens.
        MatchModel match = ArmedMatch();
        Assert.That(match.TryLaunch(Self, WarheadType.Mt10, Rival, 1, commit: true).IsSuccess, Is.True);
        MatchGlobeLayout layout = MatchGlobeLayout.Build(match, TestMatches.Topology);
        match.Phase = MatchPhase.Ended;

        Assert.That(match.Missiles, Is.Not.Empty);
        Assert.That(Scene(match, layout, armed: null).Missiles, Is.Empty);
    }
}

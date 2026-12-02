using Game.Logic;
using Metaplay.Core;

namespace Game.ClientCore.Tests;

/// <summary>
/// When the globe gets a new scene in a match: the renderer animates between scenes, so a scene is due only for a
/// change it shows, a new match, or the resync while missiles fly.
/// </summary>
[TestFixture]
public class MatchSceneSourceTests
{
    static readonly EntityId Self  = TestMatches.Nation(1);
    static readonly EntityId Rival = TestMatches.Nation(2);
    static readonly MetaTime Start = MetaTime.Epoch;

    static bool Update(MatchSceneSource source, MatchModel match, MetaTime now, WarheadType? armed = null) =>
        source.Update(match, Self, currentTickFractional: 0, armed, now);

    static readonly MetaDuration ResyncInterval = MetaDuration.FromMilliseconds(500);

    [Test]
    public void TheFirstUpdateAndAMarkedChangeCreateAScene()
    {
        MatchSceneSource source = new MatchSceneSource(TestMatches.Topology);
        MatchModel match = TestMatches.Active(Self, Rival);
        Assert.That(source.Scene, Is.Null);

        Assert.That(Update(source, match, Start), Is.True);
        Assert.That(source.Scene.Cities, Has.Count.EqualTo(2 * MatchModel.CitiesPerNation));
        Assert.That(Update(source, match, Start + MetaDuration.FromSeconds(10)), Is.False, "nothing changed and nothing flies");

        source.MarkChanged();
        Assert.That(Update(source, match, Start), Is.True);
        Assert.That(Update(source, match, Start), Is.False);
    }

    [Test]
    public void ArmingAndDroppingAWarheadCreateAScene()
    {
        MatchSceneSource source = new MatchSceneSource(TestMatches.Topology);
        MatchModel match = TestMatches.Active(Self, Rival);
        match.Nations[Self].ReadyWarheads.Add(WarheadType.Mt10);
        Update(source, match, Start);

        Assert.That(Update(source, match, Start, WarheadType.Mt10), Is.True);
        Assert.That(source.Scene.Cities.Any(city => city.Targetable), Is.True);
        Assert.That(Update(source, match, Start, WarheadType.Mt10), Is.False);

        Assert.That(Update(source, match, Start), Is.True);
        Assert.That(source.Scene.Cities.Any(city => city.Targetable), Is.False);
    }

    [Test]
    public void ANewCopyOfTheMatchGetsASceneAndALayoutOfItsOwn()
    {
        MatchSceneSource source = new MatchSceneSource(TestMatches.Topology);
        MatchModel match = TestMatches.Active(Self, Rival);
        Update(source, match, Start);
        MatchGlobeLayout layout = source.GetLayout(match);
        Assert.That(source.GetLayout(match), Is.SameAs(layout), "built once per match");

        MatchModel copy = TestMatches.Active(Self, Rival);
        Assert.That(Update(source, copy, Start), Is.True);
        Assert.That(source.GetLayout(copy), Is.Not.SameAs(layout));
    }

    [Test]
    public void MissilesInFlightResyncTheSceneUntilTheRoundEnds()
    {
        MatchSceneSource source = new MatchSceneSource(TestMatches.Topology, ResyncInterval);
        MatchModel match = TestMatches.Active(Self, Rival);
        match.Nations[Self].ReadyWarheads.Add(WarheadType.Mt10);
        Assert.That(match.TryLaunch(Self, WarheadType.Mt10, Rival, 0, commit: true).IsSuccess, Is.True);
        Update(source, match, Start);

        MetaTime beforeResync = Start + ResyncInterval - MetaDuration.FromMilliseconds(1);
        Assert.That(Update(source, match, beforeResync), Is.False);
        MetaTime resync = Start + ResyncInterval;
        Assert.That(Update(source, match, resync), Is.True);
        Assert.That(source.Scene.Missiles, Has.Count.EqualTo(1));

        // Once the round has ended, no missile is drawn, so there is nothing to resync.
        match.Phase = MatchPhase.Ended;
        source.MarkChanged();
        Update(source, match, resync);
        Assert.That(Update(source, match, resync + ResyncInterval), Is.False);
    }

    [Test]
    public void WithoutAResyncIntervalMissilesInFlightCreateNoScene()
    {
        MatchSceneSource source = new MatchSceneSource(TestMatches.Topology);
        MatchModel match = TestMatches.Active(Self, Rival);
        match.Nations[Self].ReadyWarheads.Add(WarheadType.Mt10);
        Assert.That(match.TryLaunch(Self, WarheadType.Mt10, Rival, 0, commit: true).IsSuccess, Is.True);
        Update(source, match, Start);

        Assert.That(Update(source, match, Start + MetaDuration.FromSeconds(10)), Is.False);
    }
}

namespace Game.ClientCore.Tests;

/// <summary>How a globe renderer learns which missiles launch, detonate or are withdrawn, from the scenes it shows.</summary>
[TestFixture]
public class MissileTrackerTests
{
    static MissileView CreateMissile(int id, long launchTick, long impactTick) =>
        new MissileView { Id = id, FromCityId = 1, ToCityId = 2, LaunchTick = launchTick, ImpactTick = impactTick, Megatons = 20 };

    static SceneState CreateScene(params MissileView[] missiles) => new SceneState { Missiles = missiles };

    static int[] IdsOf(IReadOnlyList<MissileView> missiles) => missiles.Select(missile => missile.Id).ToArray();

    [Test]
    public void AMissileNewToTheSceneLaunchesOnceAndFliesByTheCurrentTick()
    {
        MissileTracker tracker = new MissileTracker();
        SceneState     scene   = CreateScene(CreateMissile(1, launchTick: 100, impactTick: 200));

        tracker.Update(scene, 125);
        Assert.That(IdsOf(tracker.Launched), Is.EqualTo(new[] { 1 }));
        Assert.That(tracker.InFlight.Single().Progress, Is.EqualTo(0.25f).Within(1e-6f));

        // The same scene again, and a new scene that still lists it, launch nothing.
        tracker.Update(scene, 150);
        Assert.That(tracker.Launched, Is.Empty);
        Assert.That(tracker.InFlight.Single().Progress, Is.EqualTo(0.5f).Within(1e-6f));
        tracker.Update(CreateScene(CreateMissile(1, 100, 200)), 160);
        Assert.That(tracker.Launched, Is.Empty);
        Assert.That(tracker.InFlight, Has.Count.EqualTo(1));
    }

    [Test]
    public void AMissileDetonatesWhenItsFlightIsOverAndDoesNotLaunchAgainWhileListed()
    {
        MissileTracker tracker = new MissileTracker();
        SceneState     scene   = CreateScene(CreateMissile(1, 100, 200));
        tracker.Update(scene, 150);

        tracker.Update(scene, 200);
        Assert.That(IdsOf(tracker.Detonated), Is.EqualTo(new[] { 1 }));
        Assert.That(tracker.InFlight, Is.Empty);

        // A scene made before the impact still lists it.
        tracker.Update(CreateScene(CreateMissile(1, 100, 200)), 201);
        Assert.That((tracker.Launched, tracker.Detonated, tracker.InFlight), Is.EqualTo((Array.Empty<MissileView>(), Array.Empty<MissileView>(), Array.Empty<MissileFlight>())));
    }

    [Test]
    public void AMissileTheSceneDropsAtItsImpactDetonates()
    {
        MissileTracker tracker = new MissileTracker();
        tracker.Update(CreateScene(CreateMissile(1, 100, 200)), 150);

        // The scene drops a missile at its impact tick, which the renderer's clock may not have reached yet.
        tracker.Update(CreateScene(), 200 - MissileTracker.LandedSlackTicks);
        Assert.That(IdsOf(tracker.Detonated), Is.EqualTo(new[] { 1 }));
        Assert.That(tracker.Withdrawn, Is.Empty);
    }

    [Test]
    public void AMissileTheSceneDropsBeforeItArrivesIsWithdrawn()
    {
        MissileTracker tracker = new MissileTracker();
        tracker.Update(CreateScene(CreateMissile(1, 100, 200)), 150);

        tracker.Update(CreateScene(), 160);
        Assert.That(IdsOf(tracker.Withdrawn), Is.EqualTo(new[] { 1 }));
        Assert.That(tracker.Detonated, Is.Empty);
        Assert.That(tracker.InFlight, Is.Empty);

        // A withdrawn missile does not launch again while the scenes list it. It can launch again after a scene
        // that does not list it.
        tracker.Update(CreateScene(CreateMissile(1, 100, 200)), 161);
        Assert.That(tracker.Launched, Is.Empty);
        tracker.Update(CreateScene(), 162);
        tracker.Update(CreateScene(CreateMissile(1, 100, 200)), 163);
        Assert.That(IdsOf(tracker.Launched), Is.EqualTo(new[] { 1 }));
    }

    [Test]
    public void AMissileWhoseFlightIsOverWhenItIsFirstListedLaunchesAndDetonatesInTheSameUpdate()
    {
        MissileTracker tracker = new MissileTracker();
        tracker.Update(CreateScene(CreateMissile(1, 100, 200)), 250);
        Assert.That(IdsOf(tracker.Launched), Is.EqualTo(new[] { 1 }));
        Assert.That(IdsOf(tracker.Detonated), Is.EqualTo(new[] { 1 }));
        Assert.That(tracker.InFlight, Is.Empty);
    }

    [Test]
    public void TheChangesAreThoseOfTheLastUpdateOnly()
    {
        MissileTracker tracker = new MissileTracker();
        tracker.Update(CreateScene(CreateMissile(1, 100, 200), CreateMissile(2, 100, 300)), 150);
        tracker.Update(null, 200);
        Assert.That(IdsOf(tracker.Detonated), Is.EqualTo(new[] { 1 }));

        tracker.Update(null, 210);
        Assert.That((tracker.Launched, tracker.Detonated, tracker.Withdrawn), Is.EqualTo((Array.Empty<MissileView>(), Array.Empty<MissileView>(), Array.Empty<MissileView>())));
        Assert.That(tracker.InFlight.Select(flight => flight.Missile.Id), Is.EqualTo(new[] { 2 }));
    }

    [Test]
    public void ResetForgetsTheMissilesSoTheSameSceneLaunchesThemAgain()
    {
        MissileTracker tracker = new MissileTracker();
        SceneState     scene   = CreateScene(CreateMissile(1, 100, 200), CreateMissile(2, 100, 120));
        tracker.Update(scene, 150);
        Assert.That(IdsOf(tracker.Detonated), Is.EqualTo(new[] { 2 }));

        tracker.Reset();
        Assert.That(tracker.InFlight, Is.Empty);
        tracker.Update(scene, 150);
        Assert.That(IdsOf(tracker.Launched), Is.EqualTo(new[] { 1, 2 }));
    }
}

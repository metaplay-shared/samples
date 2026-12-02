using Game.Logic;

namespace Game.ClientCore.Tests;

/// <summary>The menu globe's demo traffic, on a clock a renderer can read between scenes.</summary>
[TestFixture]
public class DemoSceneSourceTests
{
    [Test]
    public void TheScenesMissilesAreOnTheClockARendererReads()
    {
        DemoSceneSource source = new DemoSceneSource(TestMatches.Topology);

        Assert.That(source.Update(), Is.True, "the first update creates a scene");
        Assert.That(source.Update(), Is.False, "the next is due after the update interval");

        SceneState scene = source.Scene;
        Assert.That(scene.Missiles, Is.Not.Empty);
        Assert.That(source.CurrentTickFractional, Is.GreaterThanOrEqualTo(scene.CurrentTickFractional));
        foreach (MissileView missile in scene.Missiles)
        {
            Assert.That(missile.LaunchTick, Is.LessThanOrEqualTo(source.CurrentTickFractional));
            Assert.That(missile.ImpactTick - missile.LaunchTick, Is.EqualTo(MatchModel.MissileTravelTicks));
        }
    }
}

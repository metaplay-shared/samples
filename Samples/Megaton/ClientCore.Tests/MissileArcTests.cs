using System.Numerics;

namespace Game.ClientCore.Tests;

/// <summary>The arc a renderer draws a missile's flight along.</summary>
[TestFixture]
public class MissileArcTests
{
    static readonly Vector3 From = new Vector3(WorldData.Radius, 0f, 0f);
    static readonly Vector3 To   = new Vector3(0f, WorldData.Radius, 0f);

    [Test]
    public void TheArcStartsAndEndsOnTheSurfaceAtTheTwoCities()
    {
        Assert.That(Vector3.Distance(MissileArc.ComputePosition(From, To, 0f), From), Is.LessThan(1e-3f));
        Assert.That(Vector3.Distance(MissileArc.ComputePosition(From, To, 1f), To), Is.LessThan(1e-3f));
    }

    [Test]
    public void TheArcIsHighestHalfWayAndStaysAboveTheSurface()
    {
        float apexHeight = MissileArc.ComputeApexHeight(From, To);
        Assert.That(apexHeight, Is.GreaterThan(0f));
        Assert.That(MissileArc.ComputePosition(From, To, 0.5f).Length(), Is.EqualTo(WorldData.Radius + apexHeight).Within(1e-3f));

        Vector3[] path = MissileArc.CreatePath(From, To);
        Assert.That(path, Has.Length.EqualTo(MissileArc.SegmentCount + 1));
        Assert.That(path.Select(point => point.Length()), Is.All.GreaterThanOrEqualTo(WorldData.Radius - 1e-3f));
        Assert.That(path.Select(point => point.Length()), Is.All.LessThanOrEqualTo(WorldData.Radius + apexHeight + 1e-3f));
    }

    [Test]
    public void AnArcBetweenFartherCitiesIsHigher()
    {
        Vector3 near = Vector3.Normalize(new Vector3(1f, 0.2f, 0f)) * WorldData.Radius;
        Assert.That(MissileArc.ComputeApexHeight(From, near), Is.LessThan(MissileArc.ComputeApexHeight(From, To)));
    }

    [Test]
    public void AnArcFromACityToItselfStaysAtTheCity()
    {
        Assert.That(Vector3.Distance(MissileArc.ComputePosition(From, From, 0f), From), Is.LessThan(1e-3f));
        Assert.That(MissileArc.ComputePosition(From, From, 0.5f).Length(), Is.EqualTo(WorldData.Radius + MissileArc.ComputeApexHeight(From, From)).Within(1e-3f));
    }

    [Test]
    public void ProgressRunsFromLaunchToImpactAndIsClamped()
    {
        MissileView missile = new MissileView { LaunchTick = 100, ImpactTick = 200 };
        Assert.That(MissileArc.ComputeProgress(missile, 50), Is.EqualTo(0f));
        Assert.That(MissileArc.ComputeProgress(missile, 125.5), Is.EqualTo(0.255f).Within(1e-6f));
        Assert.That(MissileArc.ComputeProgress(missile, 300), Is.EqualTo(1f));
        Assert.That(MissileArc.ComputeProgress(new MissileView { LaunchTick = 100, ImpactTick = 100 }, 100), Is.EqualTo(0f));
    }

    [Test]
    public void BiggerWarheadsAreDrawnBigger()
    {
        Assert.That(MissileArc.ComputeYieldScale(10), Is.LessThan(MissileArc.ComputeYieldScale(20)));
        Assert.That(MissileArc.ComputeYieldScale(20), Is.LessThan(MissileArc.ComputeYieldScale(100)));
        Assert.That(MissileArc.ComputeYieldScale(500), Is.EqualTo(MissileArc.ComputeYieldScale(100)), "capped at 100 megatons");
        Assert.That(MissileArc.ComputeYieldScale(0), Is.EqualTo(MissileArc.ComputeYieldScale(20)), "an unknown yield is drawn mid-sized");
    }
}

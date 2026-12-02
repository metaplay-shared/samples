using System.Numerics;

namespace Game.ClientCore.Tests;

/// <summary>The camera distance that frames the globe in an area of the view.</summary>
[TestFixture]
public class GlobeFramingTests
{
    [Test]
    public void TheAtmosphereSpansTheFramedShareOfTheAreasNarrowerSide()
    {
        foreach ((float areaSide, float viewHeight, float fov) in new[] { (448f, 896f, 50f), (896f, 896f, 50f), (300f, 1100f, 60f) })
        {
            float distance  = GlobeFraming.ComputeFramedDistance(areaSide, viewHeight, fov);
            float halfAngle = MathF.Asin(GlobeFraming.AtmosphereRadius / distance);
            float shownSide = MathF.Tan(halfAngle) / MathF.Tan(fov * MathF.PI / 360f) * viewHeight;
            Assert.That(shownSide, Is.EqualTo(GlobeFraming.FramedShare * areaSide).Within(1e-2f), $"{areaSide} in {viewHeight} at {fov} degrees");
        }
    }

    [Test]
    public void ASmallerAreaPutsTheCameraFurtherAway()
    {
        Assert.That(GlobeFraming.ComputeFramedDistance(300f, 896f, 50f), Is.GreaterThan(GlobeFraming.ComputeFramedDistance(448f, 896f, 50f)));
    }
}

/// <summary>The angles a globe camera orbits by, which the engine clients share.</summary>
[TestFixture]
public class GlobeOrbitTests
{
    [Test]
    public void FocusOnLooksFromTheDirectionAndTurningStopsShortOfThePoles()
    {
        GlobeOrbit orbit = new GlobeOrbit();
        orbit.FocusOn(new Vector3(3f, 4f, 12f));
        Vector3 direction = orbit.ComputeDirection();
        Assert.That(direction.X, Is.EqualTo(3f / 13f).Within(1e-5));
        Assert.That(direction.Y, Is.EqualTo(4f / 13f).Within(1e-5));
        Assert.That(direction.Z, Is.EqualTo(12f / 13f).Within(1e-5));

        orbit.Turn(0f, -10f);
        Assert.That(orbit.Polar, Is.EqualTo(0.15f).Within(1e-6), "it stops short of the north pole");
        orbit.FocusOn(new Vector3(0f, -1f, 0f));
        Assert.That(orbit.Polar, Is.EqualTo(MathF.PI - 0.15f).Within(1e-6), "and of the south pole");
    }
}

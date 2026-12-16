using WebClient.Components;

namespace WebClient.Tests;

/// <summary>The hand fan's layout. It is a pure function of the hand's size, so it is checked here with no browser.</summary>
[TestFixture]
public class HandFanTests
{
    /// <summary>The largest hand to check: well past any hand cap the sheets are likely to set, because the layout depends only on the count.</summary>
    const int MaxHand = 20;

    [Test]
    public void AnEmptyHandHasNoPlacements()
    {
        Assert.That(HandFanGeometry.Layout(0), Is.Empty);
        Assert.That(HandFanGeometry.Layout(-1), Is.Empty);
    }

    [Test]
    public void ASingleCardStandsUprightInTheCentre()
    {
        List<FanPlacement> fan = HandFanGeometry.Layout(1);
        Assert.That(fan, Has.Count.EqualTo(1));
        Assert.That((fan[0].OffsetX, fan[0].OffsetY, fan[0].RotationDeg), Is.EqualTo((0.0, 0.0, 0.0)));
    }

    [Test]
    public void EveryHandIsSymmetric_AndRunsLeftToRightInHandOrder()
    {
        for (int count = 2; count <= MaxHand; count++)
        {
            List<FanPlacement> fan = HandFanGeometry.Layout(count);
            Assert.That(fan, Has.Count.EqualTo(count));
            for (int ndx = 0; ndx < count; ndx++)
            {
                FanPlacement left  = fan[ndx];
                FanPlacement right = fan[count - 1 - ndx];
                Assert.That(left.OffsetX, Is.EqualTo(-right.OffsetX).Within(1e-9), $"a hand of {count}");
                Assert.That(left.RotationDeg, Is.EqualTo(-right.RotationDeg).Within(1e-9), $"a hand of {count}");
                Assert.That(left.OffsetY, Is.EqualTo(right.OffsetY).Within(1e-9), $"a hand of {count}");
                if (ndx > 0)
                    Assert.That(fan[ndx].OffsetX, Is.GreaterThan(fan[ndx - 1].OffsetX), $"a hand of {count} keeps hand order");
            }
        }
    }

    [Test]
    public void TheMiddleRidesHighest_AndTheEndsSitAtZero()
    {
        for (int count = 2; count <= MaxHand; count++)
        {
            List<FanPlacement> fan = HandFanGeometry.Layout(count);
            Assert.That(fan[0].OffsetY, Is.EqualTo(0.0).Within(1e-9), $"a hand of {count}");
            double peak = fan.Max(place => place.OffsetY);
            Assert.That(fan[(count - 1) / 2].OffsetY, Is.EqualTo(peak).Within(1e-9), $"a hand of {count}");
        }
    }

    [Test]
    public void NoFanIsWiderOrTiltsFurtherThanItsLimits()
    {
        for (int count = 2; count <= MaxHand; count++)
        {
            List<FanPlacement> fan = HandFanGeometry.Layout(count);
            Assert.That(fan[^1].OffsetX - fan[0].OffsetX, Is.LessThanOrEqualTo(HandFanGeometry.MaxWidth + 1e-9), $"a hand of {count}");
            Assert.That(Math.Abs(fan[0].RotationDeg), Is.LessThanOrEqualTo(HandFanGeometry.MaxRotationDeg + 1e-9), $"a hand of {count}");
        }
        Assert.That(Math.Abs(HandFanGeometry.Layout(MaxHand)[0].RotationDeg), Is.EqualTo(HandFanGeometry.MaxRotationDeg).Within(1e-9),
                    "the widest fan tilts exactly the most");
    }

    [Test]
    public void ASmallHandSpreadsWithoutCrowding()
    {
        List<FanPlacement> fan = HandFanGeometry.Layout(5);
        Assert.That(fan[1].OffsetX - fan[0].OffsetX, Is.EqualTo(HandFanGeometry.Spread).Within(1e-9));
    }
}

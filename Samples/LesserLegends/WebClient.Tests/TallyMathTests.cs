using WebClient.Services;

namespace WebClient.Tests;

/// <summary>The arithmetic of the post-battle tally: counters and the level bar Renown pours into.</summary>
[TestFixture]
public class TallyMathTests
{
    // Totals per level, from level 1, as in Levels.csv's shape: each level needs more than the last.
    static readonly int[] Levels = { 0, 30, 70, 120 };

    [Test]
    public void CountUp_StartsAtFromAndEndsExactlyAtTo()
    {
        Assert.That(TallyMath.CountUp(10, 45, 0), Is.EqualTo(10));
        Assert.That(TallyMath.CountUp(10, 45, 1), Is.EqualTo(45));
        Assert.That(TallyMath.CountUp(10, 45, 0.5), Is.InRange(11, 44));
        Assert.That(TallyMath.CountUp(10, 45, 7), Is.EqualTo(45), "past the end stays at the end");
    }

    [Test]
    public void Progress_IsClampedAndHandlesAnInstantStep()
    {
        Assert.That(TallyMath.Progress(50, 100, 200), Is.EqualTo(0));
        Assert.That(TallyMath.Progress(150, 100, 200), Is.EqualTo(0.5));
        Assert.That(TallyMath.Progress(500, 100, 200), Is.EqualTo(1));
        Assert.That(TallyMath.Progress(100, 100, 100), Is.EqualTo(1));
    }

    [Test]
    public void LevelBar_BeforeAnyRenownPoursShowsTheStartingLevel()
    {
        LevelBarState bar = TallyMath.LevelBar(Levels, totalBefore: 61, gained: 35, progress: 0);
        Assert.That((bar.Level, bar.Total, bar.Earned, bar.Needed), Is.EqualTo((2, 61, 31, 40)));
    }

    [Test]
    public void LevelBar_CrossesALevelAndStartsTheNextBarEmpty()
    {
        LevelBarState bar = TallyMath.LevelBar(Levels, totalBefore: 61, gained: 35, progress: 1);
        Assert.That((bar.Level, bar.Total, bar.Earned, bar.Needed), Is.EqualTo((3, 96, 26, 50)));
    }

    [Test]
    public void LevelBar_CanCrossSeveralLevelsInOneBattle()
    {
        LevelBarState bar = TallyMath.LevelBar(Levels, totalBefore: 0, gained: 75, progress: 1);
        Assert.That(bar.Level, Is.EqualTo(3));
        Assert.That(bar.Earned, Is.EqualTo(5));
    }

    [Test]
    public void LevelBar_AtTheHighestLevelIsFull()
    {
        LevelBarState bar = TallyMath.LevelBar(Levels, totalBefore: 110, gained: 40, progress: 1);
        Assert.That((bar.Level, bar.IsHighest, bar.Fill), Is.EqualTo((4, true, 1.0)));
    }

    [Test]
    public void LevelBar_ReachingALevelExactlyShowsItsEmptyBar()
    {
        LevelBarState bar = TallyMath.LevelBar(Levels, totalBefore: 20, gained: 10, progress: 1);
        Assert.That((bar.Level, bar.Earned, bar.Fill), Is.EqualTo((2, 0, 0.0)));
    }
}

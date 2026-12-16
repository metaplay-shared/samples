using WebClient.Services;

namespace WebClient.Tests;

/// <summary>The pace of the battle screen's playback: the share of each beat waited out.</summary>
[TestFixture]
public class PlaybackPaceTests
{
    [Test]
    public void EnemyPhase_PlaysFasterThanThePartysTurns()
    {
        Assert.That(PlaybackPace.Factor(0, enemyPhase: true), Is.LessThan(PlaybackPace.Factor(0, enemyPhase: false)));
    }

    [Test]
    public void LongQueue_PlaysFaster_InEitherPhase()
    {
        foreach (bool enemyPhase in new[] { false, true })
            Assert.That(PlaybackPace.Factor(20, enemyPhase), Is.LessThan(PlaybackPace.Factor(0, enemyPhase)));
    }

    [Test]
    public void Pace_HasAFloor_SoAHitStillShows()
    {
        Assert.That(PlaybackPace.Factor(50, enemyPhase: true), Is.EqualTo(PlaybackPace.Factor(50, enemyPhase: false)));
    }
}

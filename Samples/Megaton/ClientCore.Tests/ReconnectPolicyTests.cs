using Metaplay.Core;

namespace Game.ClientCore.Tests;

/// <summary>When an engine client's session loop reconnects on its own, and when it waits for the player.</summary>
[TestFixture]
public class ReconnectPolicyTests
{
    static readonly MetaTime Start = MetaTime.FromMillisecondsSinceEpoch(1_000_000);

    static MetaTime At(int seconds) => Start + MetaDuration.FromSeconds(seconds);

    [Test]
    public void TheClientReconnectsOnItsOwnThreeTimesInARowWithADoublingDelay()
    {
        ReconnectPolicy policy = new ReconnectPolicy();
        List<TimeSpan>  delays = new List<TimeSpan>();
        for (int attempt = 0; attempt < 3; attempt++)
        {
            policy.RecordSessionStart(At(attempt * 10));
            Assert.That(policy.TryScheduleAutoReconnect(autoReconnectRecommended: true, At(attempt * 10 + 5), out TimeSpan delay), Is.True);
            delays.Add(delay);
        }
        Assert.That(delays, Is.EqualTo(new[] { TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4) }));

        policy.RecordSessionStart(At(40));
        Assert.That(policy.TryScheduleAutoReconnect(autoReconnectRecommended: true, At(45), out _), Is.False);
    }

    [Test]
    public void AFailedStartCountsTowardsTheRun()
    {
        ReconnectPolicy policy = new ReconnectPolicy();
        for (int attempt = 0; attempt < ReconnectPolicy.MaxAutoReconnects; attempt++)
            Assert.That(policy.TryScheduleAutoReconnect(autoReconnectRecommended: true, At(attempt), out _), Is.True);
        Assert.That(policy.TryScheduleAutoReconnect(autoReconnectRecommended: true, At(100), out _), Is.False);
    }

    [Test]
    public void ALossTheSdkDoesNotRecommendReconnectingAfterWaitsForThePlayer()
    {
        ReconnectPolicy policy = new ReconnectPolicy();
        policy.RecordSessionStart(Start);
        Assert.That(policy.TryScheduleAutoReconnect(autoReconnectRecommended: false, At(60), out TimeSpan delay), Is.False);
        Assert.That(delay, Is.EqualTo(TimeSpan.Zero));
    }

    [Test]
    public void AStableSessionEndsTheRun()
    {
        ReconnectPolicy policy = new ReconnectPolicy();
        for (int attempt = 0; attempt < ReconnectPolicy.MaxAutoReconnects; attempt++)
            policy.TryScheduleAutoReconnect(autoReconnectRecommended: true, At(attempt), out _);

        policy.RecordSessionStart(At(10));
        Assert.That(policy.TryScheduleAutoReconnect(autoReconnectRecommended: true, At(40), out TimeSpan delay), Is.True);
        Assert.That(delay, Is.EqualTo(TimeSpan.FromSeconds(1)), "the first reconnect of a new run");
    }

    [Test]
    public void ThePlayerReconnectingEndsTheRun()
    {
        ReconnectPolicy policy = new ReconnectPolicy();
        for (int attempt = 0; attempt < ReconnectPolicy.MaxAutoReconnects; attempt++)
            policy.TryScheduleAutoReconnect(autoReconnectRecommended: true, At(attempt), out _);
        Assert.That(policy.TryScheduleAutoReconnect(autoReconnectRecommended: true, At(5), out _), Is.False);

        policy.RecordPlayerReconnect();
        Assert.That(policy.TryScheduleAutoReconnect(autoReconnectRecommended: true, At(6), out TimeSpan delay), Is.True);
        Assert.That(delay, Is.EqualTo(TimeSpan.FromSeconds(1)));
    }
}

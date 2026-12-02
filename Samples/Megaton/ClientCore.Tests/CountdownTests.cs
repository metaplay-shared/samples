using Game.Logic;

namespace Game.ClientCore.Tests;

/// <summary>The countdowns show whole seconds rounded up, so they reach 0 only when the time is up.</summary>
[TestFixture]
public class CountdownTests
{
    [TestCase(0.0, "0")]
    [TestCase(0.01, "1")]
    [TestCase(9.0, "9")]
    [TestCase(59.01, "1:00")]
    [TestCase(60.0, "1:00")]
    [TestCase(60.5, "1:01")]
    [TestCase(300.0, "5:00")]
    public void FormatRoundsUp(double seconds, string shown)
    {
        Assert.That(Countdown.Format(seconds), Is.EqualTo(shown));
    }

    [Test]
    public void SecondsUntilCountsFromBetweenTicks()
    {
        Assert.That(Countdown.ComputeSecondsUntil(99.5, 100), Is.EqualTo(0.5 / MatchModel.TicksPerSecondConst).Within(1e-9));
        Assert.That(Countdown.ComputeSecondsUntil(100.5, 100), Is.EqualTo(0));
    }

    [Test]
    public void CountdownTextKeepsItsStringUntilTheShownSecondChanges()
    {
        CountdownText text = new CountdownText(wholeSeconds => $"in {wholeSeconds}");

        string first = text.Show(9.9);
        Assert.That(first, Is.EqualTo("in 10"));
        Assert.That(text.Show(9.1), Is.SameAs(first), "the same second gives the same string");
        Assert.That(text.Show(8.9), Is.EqualTo("in 9"));
        Assert.That(new CountdownText().Show(60.5), Is.EqualTo("1:01"), "without a format, it is Countdown.Format");
    }
}

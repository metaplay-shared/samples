using WebClient.Services;

namespace WebClient.Tests;

/// <summary>How the pointer and the raised card are sent: only on a change, and at most once per interval, the latest.</summary>
[TestFixture]
public class SignalPacerTests
{
    [Test]
    public void AChange_IsSentAtOnce_AndTheSameValueNotAgain()
    {
        List<string> sent = new List<string>();
        SignalPacer<string> pacer = new SignalPacer<string>(value => { sent.Add(value); return true; });

        pacer.Set("a");
        pacer.Set("a");

        Assert.That(sent, Is.EqualTo(new[] { "a" }));
    }

    /// <summary>
    /// The waits for the interval the pacer has started, which the test ends. The clock stands still, so an interval
    /// is up only when the test ends its wait. With no synchronization context on the test's thread,
    /// <see cref="TaskCompletionSource.SetResult"/> runs the pacer's send inline, before it returns.
    /// </summary>
    readonly List<TaskCompletionSource> _waits = new List<TaskCompletionSource>();

    SignalPacer<string> PacerWithHandClock(List<string> sent)
    {
        DateTime now = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        return new SignalPacer<string>(value => { sent.Add(value); return true; }, now: () => now, delay: _ =>
        {
            TaskCompletionSource wait = new TaskCompletionSource();
            _waits.Add(wait);
            return wait.Task;
        });
    }

    [Test]
    public void ChangesWithinTheInterval_SendOnlyTheLatest_OnceItIsUp()
    {
        List<string> sent = new List<string>();
        SignalPacer<string> pacer = PacerWithHandClock(sent);

        pacer.Set("a");
        pacer.Set("b");
        pacer.Set("c");
        Assert.That(sent, Is.EqualTo(new[] { "a" }), "the interval is not up");

        _waits.Single().SetResult();
        Assert.That(sent, Is.EqualTo(new[] { "a", "c" }));
    }

    [Test]
    public void AValueThatMayNotBeSent_IsTriedAgainOnTheNextSet()
    {
        bool open = false;
        List<string> sent = new List<string>();
        SignalPacer<string> pacer = new SignalPacer<string>(value =>
        {
            if (!open)
                return false;
            sent.Add(value);
            return true;
        });

        pacer.Set("a");
        open = true;
        pacer.Set("a");

        Assert.That(sent, Is.EqualTo(new[] { "a" }));
    }

    [Test]
    public void Reset_DropsASendWaitingForTheInterval()
    {
        List<string> sent = new List<string>();
        SignalPacer<string> pacer = PacerWithHandClock(sent);

        pacer.Set("a");
        pacer.Set("b");
        pacer.Reset();
        Assert.That(pacer.Wanted, Is.Null);

        // After the reset a change is sent at once, and the next one waits for an interval of its own.
        pacer.Set("c");
        pacer.Set("d");
        Assert.That(sent, Is.EqualTo(new[] { "a", "c" }));

        _waits[0].SetResult();
        Assert.That(sent, Is.EqualTo(new[] { "a", "c" }), "the wait from before the reset sends nothing");
        _waits[1].SetResult();
        Assert.That(sent, Is.EqualTo(new[] { "a", "c", "d" }));
    }
}

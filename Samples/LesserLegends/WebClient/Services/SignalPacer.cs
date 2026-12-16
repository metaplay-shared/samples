namespace WebClient.Services;

/// <summary>
/// Sends one of this player's lasting signals, the pointer or the raised card, only when it changes, and no faster than
/// once per <see cref="Interval"/>. A change in between is sent when the interval is up, and only the latest value is
/// sent then, as the Metaplay "battler" sample did for its indicators (docs/design/pings-and-signals.md).
/// </summary>
public sealed class SignalPacer<T>
{
    /// <summary>The signal is sent at most this often. The host's budget for it (<c>SignalBudget</c>) allows this rate.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(200);

    /// <summary>Sends a value, or returns false if it may not be sent now, which leaves it unsent.</summary>
    readonly Func<T, bool> _trySend;
    /// <summary>The clock the interval is measured by, and the wait for it: the real ones, unless a test gives its own.</summary>
    readonly Func<DateTime>       _now;
    readonly Func<TimeSpan, Task> _delay;
    T        _sent;
    DateTime _sentAt;
    bool     _pending;
    /// <summary>Goes up on <see cref="Reset"/>, so a send waiting for the interval from before it is dropped.</summary>
    int      _generation;

    /// <param name="now">The time now. Defaults to <see cref="DateTime.UtcNow"/>.</param>
    /// <param name="delay">Waits the given time. Defaults to <see cref="Task.Delay(TimeSpan)"/>.</param>
    public SignalPacer(Func<T, bool> trySend, Func<DateTime>? now = null, Func<TimeSpan, Task>? delay = null)
    {
        _trySend = trySend;
        _now     = now ?? (() => DateTime.UtcNow);
        _delay   = delay ?? Task.Delay;
    }

    /// <summary>The value last set: the one sent, or the one waiting for the interval.</summary>
    public T Wanted { get; private set; }

    /// <summary>Set the signal's value: it is sent now if the interval is up, else once it is.</summary>
    public void Set(T value)
    {
        Wanted = value;
        if (_pending)
            return;
        TimeSpan wait = Interval - (_now() - _sentAt);
        if (wait <= TimeSpan.Zero)
            Flush();
        else
        {
            _pending = true;
            _ = FlushLaterAsync(wait, _generation);
        }
    }

    /// <summary>Forget what was sent and drop a send waiting, as a battle is attached or detached.</summary>
    public void Reset()
    {
        _generation++;
        Wanted   = default;
        _sent    = default;
        _sentAt  = default;
        _pending = false;
    }

    async Task FlushLaterAsync(TimeSpan wait, int generation)
    {
        await _delay(wait);
        if (generation != _generation)
            return;
        _pending = false;
        Flush();
    }

    void Flush()
    {
        if (EqualityComparer<T>.Default.Equals(Wanted, _sent) || !_trySend(Wanted))
            return;
        _sent   = Wanted;
        _sentAt = _now();
    }
}

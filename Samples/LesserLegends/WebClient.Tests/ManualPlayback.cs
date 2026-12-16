namespace WebClient.Tests;

/// <summary>
/// Runs async client code on the test's thread, one step at a time, with a clock the test advances by hand. Every
/// continuation the code posts waits in <see cref="Run"/>'s queue, and every delay it asks for waits until the test
/// ends it, so a test sees each state the code passes through, in order, with no thread racing it.
/// </summary>
public sealed class ManualPlayback : SynchronizationContext
{
    readonly Queue<(SendOrPostCallback Callback, object? State)> _posted = new Queue<(SendOrPostCallback, object?)>();
    readonly Queue<Delayed>                                        _waits  = new Queue<Delayed>();

    /// <summary>A delay asked for: its length, and how it ends.</summary>
    public sealed record Delayed(int Milliseconds, TaskCompletionSource Done);

    /// <summary>Install this as the calling thread's context. Dispose the result to put the previous one back.</summary>
    public IDisposable Install()
    {
        SynchronizationContext? previous = Current;
        SetSynchronizationContext(this);
        return new Restore(previous);
    }

    sealed class Restore(SynchronizationContext? previous) : IDisposable
    {
        public void Dispose() => SetSynchronizationContext(previous);
    }

    public override void Post(SendOrPostCallback d, object? state) => _posted.Enqueue((d, state));

    /// <summary>A delay that lasts until <see cref="EndWait"/> ends it, or until its token is cancelled.</summary>
    public Task Delay(int milliseconds, CancellationToken token)
    {
        TaskCompletionSource done = new TaskCompletionSource();
        // Unregistered once the delay ends, as Task.Delay does, so a token reused across beats holds no stale callbacks.
        CancellationTokenRegistration cancel = token.Register(() => done.TrySetCanceled(token));
        done.Task.ContinueWith(_ => cancel.Dispose(), TaskContinuationOptions.ExecuteSynchronously);
        _waits.Enqueue(new Delayed(milliseconds, done));
        return done.Task;
    }

    /// <summary>Run everything posted, and everything that posts in turn, until nothing is left to run.</summary>
    public void Run()
    {
        while (_posted.TryDequeue(out (SendOrPostCallback Callback, object? State) next))
            next.Callback(next.State);
    }

    /// <summary>The oldest delay still waiting, which <see cref="EndWait"/> ends next.</summary>
    public Delayed? Waiting
    {
        get
        {
            DropEnded();
            return _waits.TryPeek(out Delayed? wait) ? wait : null;
        }
    }

    /// <summary>End the oldest delay still waiting, then <see cref="Run"/>. Fails if none waits.</summary>
    public void EndWait()
    {
        DropEnded();
        if (!_waits.TryDequeue(out Delayed? wait))
            throw new InvalidOperationException("No delay is waiting");
        wait.Done.TrySetResult();
        Run();
    }

    /// <summary>End delays as they come until none is left waiting. Returns how many were ended.</summary>
    public int EndAllWaits()
    {
        Run();
        int ended = 0;
        while (Waiting != null)
        {
            EndWait();
            ended++;
        }
        return ended;
    }

    void DropEnded()
    {
        while (_waits.TryPeek(out Delayed? wait) && wait.Done.Task.IsCompleted)
            _waits.Dequeue();
    }
}

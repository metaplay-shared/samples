namespace WebClient.Tests;

/// <summary>
/// The matchmaker has one queue that every test client shares, so two tests queueing at once could be matched together.
/// A test that queues holds this lock from the first Play until its players are in a match or out of the queue:
/// <c>await using (await HoldQueueAsync(Page))</c> (<c>MegatonPageTest</c>). NUnit's workers are threads in one process
/// (<c>Parallelism.cs</c>), so a static semaphore covers them all.
/// </summary>
internal static class QueueLock
{
    private static readonly SemaphoreSlim Queue = new SemaphoreSlim(1, 1);

    /// <summary>
    /// How long a test waits for the lock before it fails instead of hanging. Much longer than the holders ahead of
    /// it keep it together, so reaching it means a holder never released it.
    /// </summary>
    private static readonly TimeSpan AcquireTimeout = TimeSpan.FromSeconds(600);

    /// <summary>
    /// Takes the lock. <paramref name="leaveQueueAsync"/> runs before the lock is released, and takes the holder's
    /// players out of the queue if a failed test left them there. The game server keeps a player whose page closed
    /// queued for up to its search timeout, and the matchmaker would pick that player for the next holder's match.
    /// </summary>
    public static async Task<IAsyncDisposable> AcquireAsync(Func<Task> leaveQueueAsync)
    {
        if (!await Queue.WaitAsync(AcquireTimeout))
            Assert.Fail($"Timed out after {AcquireTimeout.TotalSeconds:F0} s waiting for the queue lock.");
        return new Held(leaveQueueAsync);
    }

    private sealed class Held(Func<Task> leaveQueueAsync) : IAsyncDisposable
    {
        private int _released;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _released, 1) != 0)
                return;

            try
            {
                await leaveQueueAsync();
            }
            finally
            {
                Queue.Release();
            }
        }
    }
}

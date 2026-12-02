using Metaplay.Client;
using Metaplay.Core.Client;
using Metaplay.Core.Session;
using Metaplay.Core.Session.ConnectionStates;

namespace Game.ClientCore.Tests;

/// <summary>
/// The session loop's states and the connection overlay's texts, for connections that fail. A session that starts
/// cannot be faked, as the SDK creates <see cref="MetaplaySession"/> itself, so the connected state is not covered here.
/// </summary>
[TestFixture]
public class SessionLoopTests
{
    /// <summary>A client whose every connection attempt waits for the test to fail it.</summary>
    sealed class FakeClient : IMetaplayClient
    {
        readonly List<TaskCompletionSource<MetaplaySession>> _attempts = new List<TaskCompletionSource<MetaplaySession>>();

        public int Attempts { get { lock (_attempts) return _attempts.Count; } }

        public Task<MetaplaySession> ConnectAsync()
        {
            TaskCompletionSource<MetaplaySession> attempt = new TaskCompletionSource<MetaplaySession>(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_attempts)
                _attempts.Add(attempt);
            return attempt.Task;
        }

        TaskCompletionSource<MetaplaySession> LastAttempt { get { lock (_attempts) return _attempts[^1]; } }

        public void FailLast(ConnectionLostEvent failure) => LastAttempt.SetException(new FailedToStartSessionException(failure));

        public void ThrowLast(Exception ex) => LastAttempt.SetException(ex);

        public void CancelLast() => LastAttempt.TrySetCanceled();

        public MetaplayClientStore ClientStore => throw new NotSupportedException();

        public void Dispose() { }
    }

    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    static ConnectionLostEvent Lose(ConnectionState error) => ConnectionLostEvent.FromConnectionError(error, ConnectionStatistics.ForNewSession());

    static void WaitUntil(Func<bool> condition, string what)
    {
        DateTime deadline = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                Assert.Fail($"Timed out waiting for {what}");
            Thread.Sleep(5);
        }
    }

    CancellationTokenSource _exit = null!;
    FakeClient  _client = null!;
    SessionLoop _loop   = null!;
    Task        _running = null!;
    int         _sessionsStarted;

    [SetUp]
    public void SetUp()
    {
        _exit    = new CancellationTokenSource();
        _sessionsStarted = 0;
        _client  = new FakeClient();
        _loop    = new SessionLoop(_client, _ => _sessionsStarted++, () => { });
        _running = _loop.RunAsync(_exit.Token);
    }

    [TearDown]
    public void TearDown()
    {
        _exit.Cancel();
        // A connection attempt in flight ends when the client is disposed, which cancels it.
        if (!_running.IsCompleted && _client.Attempts > 0)
            _client.CancelLast();
        Assert.That(_running.Wait(Timeout), Is.True, "the loop exits");
        _exit.Dispose();
        _client.Dispose();
    }

    [Test]
    public void TheFirstConnectionShowsConnecting()
    {
        WaitUntil(() => _client.Attempts == 1, "the first attempt");
        Assert.That((_loop.State, _loop.OverlayTitle, _loop.OverlayText, _loop.ReconnectButtonText),
            Is.EqualTo((SessionLoopState.Connecting, "Connecting…", "Reaching the game server.", (string?)null)));
    }

    [Test]
    public void ALossTheSdkDoesNotRecommendReconnectingWaitsForThePlayer()
    {
        WaitUntil(() => _client.Attempts == 1, "the first attempt");
        ConnectionLostEvent loss = Lose(new TransientError.Closed());
        _client.FailLast(loss);

        WaitUntil(() => _loop.State == SessionLoopState.Lost, "the loop to wait for the player");
        Assert.That(_loop.ConnectionLost, Is.SameAs(loss));
        Assert.That((_loop.OverlayTitle, _loop.OverlayText, _loop.ReconnectButtonText), Is.EqualTo(("Disconnected", loss.EnglishLocalizedReason, "Reconnect")));
        Thread.Sleep(50);
        Assert.That(_client.Attempts, Is.EqualTo(1), "no attempt before the player asks");

        _loop.Reconnect();
        WaitUntil(() => _client.Attempts == 2, "the player's attempt");
        Assert.That((_loop.State, _loop.ConnectionLost, _loop.OverlayTitle), Is.EqualTo((SessionLoopState.Reconnecting, (ConnectionLostEvent?)null, "Reconnecting…")));
        Assert.That(_sessionsStarted, Is.EqualTo(0));
    }

    [Test]
    public void ALossTheSdkRecommendsReconnectingReconnectsOnItsOwn()
    {
        WaitUntil(() => _client.Attempts == 1, "the first attempt");
        _client.FailLast(Lose(new TransientError.SessionLostInBackground()));

        WaitUntil(() => _loop.State == SessionLoopState.Reconnecting, "the loop to reconnect");
        Assert.That((_loop.OverlayText, _loop.ReconnectButtonText), Is.EqualTo(("Getting you back into the game.", (string?)null)));
        WaitUntil(() => _client.Attempts == 2, "the loop's own attempt");
    }

    [Test]
    public void AnUnexpectedErrorIsAClientSideLoss()
    {
        WaitUntil(() => _client.Attempts == 1, "the first attempt");
        _client.ThrowLast(new InvalidOperationException("unexpected"));

        WaitUntil(() => _loop.State == SessionLoopState.Lost, "the loop to wait for the player");
        Assert.That(_loop.ConnectionLost.Reason, Is.EqualTo(ConnectionLostReason.InternalError));
        Assert.That(_loop.ReconnectButtonText, Is.EqualTo("Reconnect"));
    }

    [Test]
    public void ALossReconnectingCannotHelpHasNoButton()
    {
        WaitUntil(() => _client.Attempts == 1, "the first attempt");
        _client.FailLast(Lose(new TerminalError.ClientSideConnectionError(
            new TerminalError.ClientSideConnectionError.CannotWriteCredentialsOnDiskError(new IOException("disk full")))));

        WaitUntil(() => _loop.State == SessionLoopState.Lost, "the loop to wait for the player");
        Assert.That(_loop.ConnectionLost.IsRetryable, Is.False);
        Assert.That(_loop.ReconnectButtonText, Is.Null);
    }

    [Test]
    public void TheLoopExitsWhileWaitingForThePlayer()
    {
        WaitUntil(() => _client.Attempts == 1, "the first attempt");
        _client.FailLast(Lose(new TransientError.Closed()));
        WaitUntil(() => _loop.State == SessionLoopState.Lost, "the loop to wait for the player");

        _exit.Cancel();
        Assert.That(_running.Wait(Timeout), Is.True);
        Assert.That(_client.Attempts, Is.EqualTo(1));
    }
}

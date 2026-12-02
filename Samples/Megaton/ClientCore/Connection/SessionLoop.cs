using System;
using System.Threading;
using System.Threading.Tasks;
using Metaplay.Client;
using Metaplay.Core;
using Metaplay.Core.Session;
using Metaplay.Core.Session.ConnectionStates;

namespace Game.ClientCore
{
    /// <summary>Where the connection to the game server is, for the connection overlay.</summary>
    public enum SessionLoopState
    {
        /// <summary>Connecting for the first time.</summary>
        Connecting,
        Connected,
        /// <summary>Connecting again on its own after a session failed to start or was lost.</summary>
        Reconnecting,
        /// <summary>A session failed to start or was lost, and the loop waits for the player (<see cref="SessionLoop.Reconnect"/>).</summary>
        Lost,
    }

    /// <summary>
    /// An engine client's session loop: connects to the game server, starts a session, runs it until it ends, and
    /// connects again. After a loss it reconnects on its own or waits for the player to press Reconnect, as
    /// <see cref="ReconnectPolicy"/> decides. An unexpected error counts as a client-side connection loss.
    ///
    /// The loop runs on the engine's main thread, which the engine returns <c>await</c> continuations to, so the game
    /// reads the session's models directly. The web client's session loop is in <c>WebClientBase/</c> and follows the
    /// same reconnect rules.
    /// </summary>
    public sealed class SessionLoop
    {
        readonly IMetaplayClient         _client;
        readonly Action<MetaplaySession> _onSessionStarted;
        readonly Action                  _onSessionEnded;
        readonly ReconnectPolicy         _reconnectPolicy = new ReconnectPolicy();
        TaskCompletionSource<bool>       _reconnectSignal;

        public SessionLoopState State { get; private set; } = SessionLoopState.Connecting;

        /// <summary>The running session, or null while connecting or after a loss.</summary>
        public MetaplaySession Session { get; private set; }

        /// <summary>The loss the loop waits for the player to reconnect after, or null when it does not wait.</summary>
        public ConnectionLostEvent ConnectionLost { get; private set; }

        /// <param name="onSessionStarted">
        /// Called when a session has started, before the SDK is told the start completed. An exception from it fails
        /// the session's start.
        /// </param>
        /// <param name="onSessionEnded">Called when a session that <paramref name="onSessionStarted"/> was called for has ended.</param>
        public SessionLoop(IMetaplayClient client, Action<MetaplaySession> onSessionStarted, Action onSessionEnded)
        {
            _client           = client;
            _onSessionStarted = onSessionStarted;
            _onSessionEnded   = onSessionEnded;
        }

        /// <summary>The connection overlay's title, or null while connected.</summary>
        public string OverlayTitle
        {
            get
            {
                switch (State)
                {
                    case SessionLoopState.Connecting:   return "Connecting…";
                    case SessionLoopState.Reconnecting: return "Reconnecting…";
                    case SessionLoopState.Lost:
                        switch (ConnectionLost.Reason)
                        {
                            case ConnectionLostReason.LoggedInElsewhere:   return "Playing elsewhere";
                            case ConnectionLostReason.ServerMaintenance:   return "Down for maintenance";
                            case ConnectionLostReason.ClientVersionTooOld: return "Game updated";
                            case ConnectionLostReason.PlayerIsBanned:      return "Account banned";
                            // Covers ConnectionLost, which is the generic reason, and every reason not listed above.
                            default:                                       return "Disconnected";
                        }
                    default:
                        return null;
                }
            }
        }

        /// <summary>The connection overlay's text under its title, or null while connected.</summary>
        public string OverlayText
        {
            get
            {
                switch (State)
                {
                    case SessionLoopState.Connecting:   return "Reaching the game server.";
                    case SessionLoopState.Reconnecting: return "Getting you back into the game.";
                    case SessionLoopState.Lost:         return ConnectionLost.EnglishLocalizedReason;
                    default:                            return null;
                }
            }
        }

        /// <summary>
        /// The text of the button that calls <see cref="Reconnect"/>, or null when the overlay has no such button: while
        /// the loop does not wait for the player, or when reconnecting cannot help
        /// (<see cref="ConnectionLostEvent.IsRetryable"/>).
        /// </summary>
        public string ReconnectButtonText
        {
            get
            {
                if (State != SessionLoopState.Lost || !ConnectionLost.IsRetryable)
                    return null;
                return ConnectionLost.Reason == ConnectionLostReason.LoggedInElsewhere ? "Play here" : "Reconnect";
            }
        }

        /// <summary>Reconnect after the loss in <see cref="ConnectionLost"/>, at the player's request.</summary>
        public void Reconnect() => _reconnectSignal?.TrySetResult(true);

        /// <summary>
        /// Connect, run sessions and reconnect until <paramref name="exitRequested"/> is cancelled. A session that is
        /// running then is closed gracefully. The task does not fault. A connection attempt in flight does not observe
        /// <paramref name="exitRequested"/>: disposing the client cancels it.
        /// </summary>
        public async Task RunAsync(CancellationToken exitRequested)
        {
            // Completes, as cancelled, when the exit is requested.
            Task exit = Task.Delay(Timeout.Infinite, exitRequested);

            while (!exitRequested.IsCancellationRequested)
            {
                ConnectionLostEvent connectionLost;
                try
                {
                    connectionLost = await RunSessionAsync(exit);
                }
                catch (Exception ex)
                {
                    // An exception that escaped the loop would end connecting for good. The exception ends the session
                    // instead, and the policy handles it as a client-side loss.
                    DebugLog.Error("Session loop failed: {Exception}", ex);
                    connectionLost = ConnectionLostEvent.FromConnectionError(
                        new TerminalError.ClientSideConnectionError(ex, nameof(RunSessionAsync)),
                        ConnectionStatistics.ForNewSession());
                    await EndSessionAfterErrorAsync();
                }

                if (connectionLost == null)
                    return;

                await WaitBeforeReconnectAsync(connectionLost, exit);
            }
        }

        /// <summary>Connect and run one session until it ends. Returns why it ended, or null when the game is exiting.</summary>
        async Task<ConnectionLostEvent> RunSessionAsync(Task exit)
        {
            MetaplaySession session;
            try
            {
                session = await _client.ConnectAsync();
            }
            catch (FailedToStartSessionException ex)
            {
                DebugLog.Warning("Failed to start a session: {Reason}", ex.Failure.EnglishLocalizedReason);
                return ex.Failure;
            }
            catch (Exception ex) when (ex is OperationCanceledException || ex is ObjectDisposedException)
            {
                // The client was disposed while connecting: the game is exiting.
                return null;
            }

            Session = session;
            try
            {
                _onSessionStarted(session);
                session.SessionStartComplete();
            }
            catch (Exception ex)
            {
                DebugLog.Error("Session start failed: {Exception}", ex);
                Session = null;
                _onSessionEnded();
                return session.SessionStartFailed(ex);
            }

            _reconnectPolicy.RecordSessionStart(MetaTime.Now);
            State = SessionLoopState.Connected;

            Task<ConnectionLostEvent> sessionEnd = session.WaitForSessionEndAsync();
            await Task.WhenAny(sessionEnd, exit);
            Session = null;
            _onSessionEnded();

            if (!sessionEnd.IsCompleted)
            {
                // The game is exiting. A graceful close flushes what the client has not sent yet.
                await CloseQuietlyAsync(session);
                return null;
            }

            ConnectionLostEvent connectionLost = await sessionEnd;
            DebugLog.Information("Session ended: {Reason}", connectionLost.EnglishLocalizedReason);
            return connectionLost;
        }

        /// <summary>After an unexpected error, close the session if it is still up, and tell the game it ended.</summary>
        async Task EndSessionAfterErrorAsync()
        {
            MetaplaySession session = Session;
            if (session == null)
                return;
            Session = null;
            _onSessionEnded();
            await CloseQuietlyAsync(session);
        }

        static async Task CloseQuietlyAsync(MetaplaySession session)
        {
            if (session.WaitForSessionEndAsync().IsCompleted)
                return;
            try
            {
                await session.CloseAsync();
            }
            catch (OperationCanceledException)
            {
                // The game deinitialized the SDK while the session closed, which cancels the close. The game is
                // exiting either way, so this is not a failure.
            }
            catch (Exception ex)
            {
                DebugLog.Warning("Session did not close gracefully: {Exception}", ex);
            }
        }

        /// <summary>
        /// Wait before the next connection: a moment when the loop reconnects on its own, or otherwise until the player
        /// reconnects, with the loss in <see cref="ConnectionLost"/> meanwhile.
        /// </summary>
        async Task WaitBeforeReconnectAsync(ConnectionLostEvent connectionLost, Task exit)
        {
            if (_reconnectPolicy.TryScheduleAutoReconnect(connectionLost.AutoReconnectRecommended, MetaTime.Now, out TimeSpan delay))
            {
                DebugLog.Information("Reconnecting in {Delay}", delay);
                State = SessionLoopState.Reconnecting;
                await Task.WhenAny(Task.Delay(delay), exit);
                return;
            }

            DebugLog.Information("Waiting for the player to reconnect ({Reason})", connectionLost.Reason);
            // The loss is set before the state and cleared after it, for a reader on another thread: while the state is
            // Lost, the loss is there to read.
            ConnectionLost   = connectionLost;
            _reconnectSignal = new TaskCompletionSource<bool>();
            State            = SessionLoopState.Lost;
            await Task.WhenAny(_reconnectSignal.Task, exit);
            _reconnectSignal = null;

            _reconnectPolicy.RecordPlayerReconnect();
            State          = SessionLoopState.Reconnecting;
            ConnectionLost = null;
        }
    }
}

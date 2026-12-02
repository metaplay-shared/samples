using System;
using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Message;
using Metaplay.Core.MultiplayerEntity;

namespace Game.ClientCore
{
    /// <summary>
    /// A client's way from the main menu through matchmaking into a match, and what the menu shows on the way. It
    /// sends the player's requests and tracks the server's answers (<see cref="MatchmakingRequestState"/>). The match
    /// arrives as an entity association, which the SDK attaches to <see cref="MatchClient"/>.
    ///
    /// The client that owns the flow sets <see cref="IsOfflineMode"/>, and has the flow listen for the server's
    /// matchmaking messages (<see cref="ListenTo"/>). It tells the flow when a session starts
    /// (<see cref="OnSessionStarted"/>) and ends (<see cref="OnSessionEnded"/>).
    /// </summary>
    public sealed class MatchmakingFlow
    {
        readonly MatchmakingRequestState _requests = new MatchmakingRequestState();
        readonly Action<MetaMessage>     _sendToServer;

        /// <summary>
        /// The client side of the match the player is in. It lives for the whole app, and the SDK attaches and
        /// detaches it as the session's match association changes.
        /// </summary>
        public MatchClient MatchClient { get; }

        /// <param name="matchListener">The listener of every match model the match client gets, in every session.</param>
        public MatchmakingFlow(MatchClient matchClient, Action<MetaMessage> sendToServer, IMatchModelClientListener matchListener)
        {
            MatchClient   = matchClient;
            _sendToServer = sendToServer;

            MatchClient.SetClientListeners(model => ((MatchModel)model).ClientListener = matchListener);

            // The sub-client's phase changes when a match attaches to it or detaches from it. A player in a match is
            // out of the queue, and the server sends no status for taking a seat.
            MatchClient.PhaseChanged += () =>
            {
                if (Match != null)
                    _requests.RecordMatchJoined();
            };
        }

        /// <summary>
        /// Whether the client runs in offline mode, with no game server, and so no matchmaking or matches. The client
        /// sets it before the first session.
        /// </summary>
        public bool IsOfflineMode { get; set; }

        public bool HasSession { get; private set; }

        /// <summary>The local player's id, or null before the first session.</summary>
        public EntityId? PlayerId { get; private set; }

        /// <summary>The match the player is in, or null.</summary>
        public MatchModel Match => MatchClient.Model;

        /// <summary>
        /// Whether the player is in a match whose model has not arrived yet, so <see cref="Match"/> is still null: a
        /// session that starts in a match, or a seat just taken.
        /// </summary>
        public bool IsLoadingMatch => MatchClient.Phase == MultiplayerEntityClientPhase.LoadingEntity;

        /// <summary>The matchmaking status the server last reported, or NotQueued in a match.</summary>
        public MatchmakingStatus Status => _requests.Status;

        /// <summary>How many Play and Leave queue requests the server has not answered yet.</summary>
        public int UnansweredRequests => _requests.UnansweredRequests;

        /// <summary>Whether Play is waiting for the server's answer.</summary>
        public bool IsJoiningQueue => HasSession && _requests.IsJoiningQueue(hasMatch: Match != null);

        /// <summary>Whether the player is waiting in the queue for a match.</summary>
        public bool IsInQueue => HasSession && _requests.IsSearching(hasMatch: Match != null);

        /// <summary>Whether the player can press Start now or Leave queue.</summary>
        public bool CanActInQueue => HasSession && _requests.CanActInQueue(hasMatch: Match != null);

        /// <summary>
        /// Which screen shows. Outside a session it is the menu, under the client's connection overlay. In an active
        /// round the player plays while their nation is in it, and otherwise watches.
        /// </summary>
        public ClientScreen ComputeScreen() =>
            HasSession ? ComputeScreen(Match, PlayerId, showsFindingMatch: IsInQueue) : ClientScreen.Menu;

        /// <summary>
        /// Which screen shows in a session for <paramref name="match"/>, the match the player is in or null, and
        /// whether the menu shows the match-finding dialog: the player is queued and has not pressed Leave queue.
        /// </summary>
        internal static ClientScreen ComputeScreen(MatchModel match, EntityId? playerId, bool showsFindingMatch)
        {
            if (match == null)
                return showsFindingMatch ? ClientScreen.FindingMatch : ClientScreen.Menu;

            switch (match.Phase)
            {
                case MatchPhase.Starting:
                    return ClientScreen.Briefing;
                case MatchPhase.Active:
                    bool isPlaying = playerId is EntityId id && match.Nations.TryGetValue(id, out MatchNationState self) && !self.IsEliminated;
                    return isPlaying ? ClientScreen.Match : ClientScreen.Eliminated;
                default:
                    return ClientScreen.RoundOver;
            }
        }

        /// <summary>
        /// Whether the menu's Play button can be pressed: in a session with the game server, with no match loading, no
        /// Play waiting for the server's answer, and the player not queued.
        /// </summary>
        public bool CanPressPlay => HasSession && !IsOfflineMode && !IsLoadingMatch && !IsJoiningQueue && !IsInQueue;

        public string PlayButtonText => IsJoiningQueue ? "JOINING…" : "PLAY";

        /// <summary>Whether the last Play failed, which <see cref="MenuNote"/> then says.</summary>
        public bool ShowsJoinFailed => Status == MatchmakingStatus.Unavailable && !IsJoiningQueue;

        /// <summary>The note under Play: that offline mode has no matches, that the last Play failed, or null.</summary>
        public string MenuNote
        {
            get
            {
                if (!HasSession)
                    return null;
                if (IsOfflineMode)
                    return "Matches need the game server. Offline mode reaches the menu only.";
                return ShowsJoinFailed ? "Couldn't join matchmaking. Try again." : null;
            }
        }

        /// <summary>
        /// Whether the match is on its way, which the match-finding dialog shows instead of a countdown: the player
        /// pressed Start now, or the wait the server reported has run out.
        /// </summary>
        bool IsMatchStarting(MetaTime now) =>
            _requests.HasAskedToStartNow || _requests.ComputeRemainingWait(now) == MetaDuration.Zero;

        /// <summary>
        /// What the match-finding dialog says at the client's time <paramref name="now"/>: the longest the player
        /// still waits (<see cref="MatchmakingStatusUpdate.StartsWithin"/>), or that the match is on its way. A match
        /// can form sooner, when other players were already waiting or the table fills.
        /// </summary>
        public string FormatQueueCountdown(MetaTime now) =>
            IsMatchStarting(now) ? "Starting…" : _queueCountdown.Show(_requests.ComputeRemainingWait(now).Milliseconds / 1000.0);

        /// <summary>The queue countdown's text, which changes once a second, while the dialog asks for it every frame.</summary>
        readonly CountdownText _queueCountdown = new CountdownText(wholeSeconds => $"Starting in {Countdown.Format(wholeSeconds)}…");

        /// <summary>
        /// The match's current tick as a continuous value: the model's whole tick plus the SDK presentation clock's
        /// sub-tick part. Countdowns and missile flights read it, so they move smoothly between ticks. 0 while the
        /// match client has no model.
        /// </summary>
        public double MatchCurrentTickFractional
        {
            get
            {
                MultiplayerEntityClientContext<MatchModel> context = MatchClient.Context;
                return context == null ? 0 : context.CommittedModel.CurrentTick + context.CurrentTickPresentationSubframeRatio;
            }
        }

        /// <summary>Ask the server to queue the player. The server answers with a status.</summary>
        public void FindMatch()
        {
            _requests.RecordPlaySent();
            _sendToServer(new MatchmakingEnterRequest());
        }

        /// <summary>Ask the server to take the player out of the queue. The server answers with a status.</summary>
        public void LeaveQueue()
        {
            _requests.RecordLeaveQueueSent();
            _sendToServer(new MatchmakingCancelRequest());
        }

        /// <summary>Leave the current match and return to the main menu.</summary>
        public void LeaveMatch() => _sendToServer(new MatchLeaveRequest());

        /// <summary>
        /// Ask the server to form a match now, with CPU nations in the empty seats. Does nothing unless the player
        /// can act in the queue.
        /// </summary>
        public void StartMatchNow()
        {
            if (!CanActInQueue)
                return;

            _requests.RecordStartNowSent();
            _sendToServer(new MatchmakingStartNowRequest());
        }

        /// <summary>
        /// Listen for the matchmaking messages the player's actor sends: <see cref="MatchmakingStatusUpdate"/> and
        /// <see cref="MatchmakingSearchEnded"/>. They arrive through the connection's message dispatcher, which exists
        /// only after <c>MetaplayClient.Create</c>. A client whose flow goes away while the SDK lives on calls
        /// <see cref="StopListening"/>.
        /// </summary>
        public void ListenTo(IMessageDispatcher dispatcher)
        {
            dispatcher.AddListener<MatchmakingStatusUpdate>(OnStatusUpdateNow);
            dispatcher.AddListener<MatchmakingSearchEnded>(OnSearchEnded);
        }

        public void StopListening(IMessageDispatcher dispatcher)
        {
            dispatcher.RemoveListener<MatchmakingStatusUpdate>(OnStatusUpdateNow);
            dispatcher.RemoveListener<MatchmakingSearchEnded>(OnSearchEnded);
        }

        void OnStatusUpdateNow(MatchmakingStatusUpdate update) => OnStatusUpdate(update, MetaTime.Now);

        /// <summary>The server answered a Play or Leave queue request, at the client's time <paramref name="now"/>.</summary>
        public void OnStatusUpdate(MatchmakingStatusUpdate update, MetaTime now) => _requests.ApplyStatus(update, now);

        /// <summary>The server took the player out of the queue by itself.</summary>
        public void OnSearchEnded(MatchmakingSearchEnded _) => _requests.ApplySearchEnded();

        /// <summary>
        /// A session started, for <paramref name="playerId"/>. The request state starts over
        /// (<see cref="MatchmakingRequestState.Reset"/>).
        /// </summary>
        public void OnSessionStarted(EntityId playerId)
        {
            _requests.Reset();
            PlayerId   = playerId;
            HasSession = true;
        }

        /// <summary>The session ended. Until the next one starts, the menu shows with Play disabled.</summary>
        public void OnSessionEnded() => HasSession = false;
    }
}

using Game.ClientCore;
using Game.Logic;
using Game.UnityClient.Globe;
using Metaplay.Client;
using Metaplay.Core;
using Metaplay.Core.Client;
using Metaplay.Core.Message;
using Metaplay.Unity;
using Metaplay.Unity.DefaultIntegration;
using System;
using System.IO;
using System.Threading;
using UnityEngine;
using EntityId = Metaplay.Core.EntityId;

// This file contains Metaplay sample code. It can be adapted to suit your project's needs or you can
// replace the functionality completely with your own.
namespace Game.UnityClient
{
    /// <summary>
    /// The client's lifetime: the Metaplay SDK with the match sub-client, the session loop
    /// (<see cref="SessionLoop"/>), the matchmaking flow (<see cref="Matchmaking"/>) and what the screens and the globe
    /// show (<see cref="Presenter"/>). It updates the presenter first each frame, and the screens and the globe read it
    /// after.
    ///
    /// In a development player, the command line can ask for a recorded match instead of a session
    /// (<see cref="ReplayOptions"/>, <c>docs/video-capture.md</c>): the presenter then shows <see cref="Replay"/> from
    /// the side of the nation in the chosen seat, and the client connects to no server.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public sealed class ApplicationStateManager : MonoBehaviour, IMatchModelClientListener
    {
        /// <summary>The imported globe, whose blocs and cities the presenter places a match's nations on.</summary>
        [SerializeField] GlobeAsset _globe;

        /// <summary>
        /// The player's way through matchmaking into a match (<c>ClientCore/Matchmaking/MatchmakingFlow.cs</c>). It owns
        /// the match sub-client.
        /// </summary>
        public MatchmakingFlow Matchmaking { get; private set; }

        /// <summary>
        /// Which screen shows, the match screen's controls and the globe's scenes (<c>ClientCore/Match/MatchPresenter.cs</c>),
        /// brought up to date at the start of each frame.
        /// </summary>
        public MatchPresenter Presenter { get; private set; }

        /// <summary>
        /// The session loop (<c>ClientCore/Connection/SessionLoop.cs</c>): where the connection is, and what the connection
        /// overlay says.
        /// </summary>
        public SessionLoop SessionLoop { get; private set; }

        /// <summary>
        /// The recorded match the screens and the globe show instead of a session's, or null. It goes one frame up in
        /// each rendered frame until a frame is set (<see cref="ReplayPlayback.SetFrame"/>).
        /// </summary>
        public ReplayPlayback Replay { get; private set; }

        readonly CancellationTokenSource _exitRequested = new CancellationTokenSource();
        SessionLoopState? _loggedConnection;
        ClientScreen?     _loggedScreen;

        void Awake()
        {
            Matchmaking = new MatchmakingFlow(new MatchClient(), SendToServer, matchListener: this);
            Presenter   = new MatchPresenter(Matchmaking, _globe.CreateTopology());

            MetaplayClient.Initialize(new MetaplayClientOptions
            {
                AdditionalClients = new IMetaplaySubClient[] { Matchmaking.MatchClient },
            });
            Matchmaking.IsOfflineMode = MetaplayClient.Connection.Endpoint.IsOfflineMode;
            try
            {
                DevelopmentServerPorts.ApplyFromCommandLine();
            }
            catch (ArgumentException ex)
            {
                Debug.LogError($"[Megaton] {ex.Message}");
                Application.Quit(1);
            }

            Matchmaking.ListenTo(MetaplaySDK.MessageDispatcher);

            SessionLoop = new SessionLoop(MetaplayClient.State, session => Matchmaking.OnSessionStarted(session.PlayerId), Matchmaking.OnSessionEnded);
#if DEBUG
            if (TryStartReplay())
                return;
#endif
            _ = SessionLoop.RunAsync(_exitRequested.Token);
        }

        /// <summary>
        /// Load the recorded match the command line names, if it names one, and show it instead of connecting. The
        /// engine's clock then advances <see cref="MatchReplay.FramesPerSecond"/> frames a second of game time however
        /// long each frame takes to draw, so <see cref="Time.time"/>, <see cref="Time.deltaTime"/>, the particles and the
        /// screens' animations follow the replay's frames. Quits with exit code 1 when the switches or the file are wrong.
        /// </summary>
        bool TryStartReplay()
        {
            Replay = ReplayPlayback.TryCreateFromArguments(Environment.GetCommandLineArgs(), File.ReadAllBytes, listener: this, out string description, out string error);
            if (error != null)
            {
                Debug.LogError($"[Megaton] {error}");
                Application.Quit(1);
                return true;
            }
            if (Replay == null)
                return false;

            Time.captureFramerate = MatchReplay.FramesPerSecond;
            Debug.Log($"[Megaton] Showing the recorded match {description}");
            return true;
        }

        void OnDestroy()
        {
            // Deinitializing disposes the client, which ends a connection attempt in flight and drops the session without
            // closing it: the server sees a lost connection.
            _exitRequested.Cancel();
            if (MetaplayClient.IsInitialized)
            {
                Matchmaking.StopListening(MetaplaySDK.MessageDispatcher);
                MetaplayClient.Deinitialize();
            }
        }

        void Update()
        {
            if (Replay != null)
                Replay.Update(Presenter);
            else
                Presenter.Update(MetaTime.Now);

            // The connection's and the screen's changes are the log's milestones, for the people reading a player log.
            if (SessionLoop.State != _loggedConnection)
            {
                _loggedConnection = SessionLoop.State;
                Debug.Log($"[Megaton] Connection: {SessionLoop.State}");
            }
            if (Presenter.Screen != _loggedScreen)
            {
                _loggedScreen = Presenter.Screen;
                Debug.Log($"[Megaton] Screen: {Presenter.Screen}");
            }
        }

        /// <summary>Sends a session message to the player's server actor.</summary>
        static void SendToServer(MetaMessage message) => MetaplaySDK.MessageDispatcher.SendMessage(message);

        void IMatchModelClientListener.MatchChanged() => Presenter.OnMatchChanged();
    }
}

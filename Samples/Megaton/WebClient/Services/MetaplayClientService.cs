using Game.ClientCore;
using Game.Logic;
using Metaplay.Client;
using Metaplay.Core;
using Metaplay.Core.Client;
using Metaplay.Core.MultiplayerEntity;
using Metaplay.Core.Message;
using Metaplay.Core.Session;
using Metaplay.Unity;
using System.Diagnostics;
using WebClient.Globe;
using WebClient.Testing;
using WebClientBase.Services;

namespace WebClient.Services;

/// <summary>
/// The game's Metaplay client service. <see cref="MetaplayClientServiceBase{TModel}"/> manages the connection. This
/// class owns the matchmaking flow and the match presenter, and decides when the UI renders.
/// </summary>
public class MetaplayClientService : MetaplayClientServiceBase<PlayerModel>, IPlayerModelClientListener, IMatchModelClientListener
{
    public MetaplayClientService()
    {
        // The browser tests (Testing/) call static JS-invokable methods, which cannot reach the service through
        // dependency injection, so the service hands itself to them here.
        TestStateHook.Client = this;
        Matchmaking = new MatchmakingFlow(new MatchClient(), SendToServer, matchListener: this);
        OnFrame += RunFrame;
    }

    /// <summary>The matchmaking flow that every engine's client shares. It owns the match sub-client.</summary>
    public MatchmakingFlow Matchmaking { get; }

    /// <summary>
    /// What the screens and the globe show. Null until the baked globe has loaded (<see cref="LoadPresenterAsync"/>).
    /// It is updated at the start of every frame, before the pages' own frame work.
    /// </summary>
    public MatchPresenter? Presenter { get; private set; }

    /// <summary>
    /// Create <see cref="Presenter"/> once the baked globe's topology has loaded. Later calls do nothing.
    /// </summary>
    public async Task LoadPresenterAsync(HttpClient http)
    {
        if (Presenter != null)
            return;
        WorldTopology topology = await WorldDataLoader.LoadTopologyAsync(http);
        // globe.js estimates the match's tick between scenes, so it needs a new scene every 500 ms while missiles fly.
        Presenter ??= new MatchPresenter(Matchmaking, topology, sceneResyncInterval: MetaDuration.FromMilliseconds(500));
        RequestRender();
    }

    /// <summary>
    /// The recorded match the screens and the globe show instead of the player's own, for a video capture, or null.
    /// The page loads it from its <c>?megaton-replay</c> switch. It stays on its first frame until the video scenario
    /// sets another (<c>Testing/TestStateHook.cs</c>).
    /// </summary>
    public ReplayPlayback? Playback { get; private set; }

    /// <summary>Show the recorded match at <paramref name="url"/> instead of the player's own matches.</summary>
    public async Task LoadPlaybackAsync(HttpClient http, string url, int seatIndex)
    {
        Playback = new ReplayPlayback(await http.GetByteArrayAsync(url), seatIndex, advancesByItself: false, listener: this);
        RequestRender();
    }

    protected override IMetaplayClient CreateClient()
    {
        IMetaplayClient client = MetaplayClient.Create(additionalClients: new IMetaplaySubClient[] { Matchmaking.MatchClient });

        Matchmaking.ListenTo(MetaplaySDK.MessageDispatcher);

        Matchmaking.IsOfflineMode = IEnvironmentConfigProvider.Get().ConnectionEndpointConfig.IsOfflineMode;
        return client;
    }

    /// <summary>Sends a session message to the player's server actor from the SDK's main thread.</summary>
    static void SendToServer(MetaMessage message) =>
        MetaplaySDK.RunOnMainThreadAsync(() => MetaplaySDK.MessageDispatcher.SendMessage(message));

    protected override void OnSessionStarted(MetaplaySession session)
    {
        if (session.PlayerContext.Model is PlayerModel playerModel)
            playerModel.ClientListener = this;

        Matchmaking.OnSessionStarted(session.PlayerId);
    }

    protected override void OnSessionEnded(ConnectionLostEvent connectionLost) => Matchmaking.OnSessionEnded();

    #region Rendering

    /// <summary>
    /// The UI renders only when something it shows changes: on a client action, on a connection change, on a match
    /// event (<see cref="IMatchModelClientListener.MatchChanged"/>), and when <see cref="RequestFrameRenders"/> asks.
    /// </summary>
    protected override bool RenderEveryFrame => false;

    /// <summary>
    /// How often the UI renders while the player is in the queue or a match. The charge rings and the countdowns
    /// change with time, and no listener is called when a warhead finishes charging or the round starts.
    /// </summary>
    static readonly TimeSpan PeriodicRenderInterval = TimeSpan.FromMilliseconds(100);

    long _lastPeriodicRenderAt;

    void RunFrame()
    {
        if (Playback != null && Presenter != null)
        {
            if (Playback.Update(Presenter))
                RequestRender();
        }
        else
            Presenter?.Update(MetaTime.Now);
        RequestFrameRenders();
    }

    /// <summary>
    /// What the menu and the match screens showed at the last frame. RequestFrameRenders requests a render when it
    /// changes. MatchModel does not override Equals, so the match compares by reference.
    /// </summary>
    (bool IsInQueue, MatchModel? Match, MatchmakingStatus Status, bool IsJoiningQueue) _lastFrame = (false, null, MatchmakingStatus.NotQueued, false);

    /// <summary>
    /// Requests the renders that no listener requests: when the player joins or leaves the queue, when a match attaches
    /// or detaches, when the matchmaking status changes, and every <see cref="PeriodicRenderInterval"/> while the
    /// player is in the queue or a match that has not ended. The round's result does not change, and the round's end
    /// requests its own render (<see cref="IMatchModelClientListener.MatchChanged"/>).
    /// </summary>
    void RequestFrameRenders()
    {
        bool        isInQueue = Matchmaking.IsInQueue;
        MatchModel? match     = Matchmaking.Match;
        (bool, MatchModel?, MatchmakingStatus, bool) frame = (isInQueue, match, Matchmaking.Status, Matchmaking.IsJoiningQueue);
        if (!frame.Equals(_lastFrame))
        {
            _lastFrame = frame;
            RequestRender();
        }

        if ((isInQueue || (match != null && match.Phase != MatchPhase.Ended)) && Stopwatch.GetElapsedTime(_lastPeriodicRenderAt) >= PeriodicRenderInterval)
        {
            _lastPeriodicRenderAt = Stopwatch.GetTimestamp();
            RequestRender();
        }
    }

    #endregion

    #region Model client listeners

    // IPlayerModelClientListener has no callbacks: what the UI shows of the player changes only in client actions,
    // which request a render themselves.

    void IMatchModelClientListener.MatchChanged()
    {
        RequestRender();
        Presenter?.OnMatchChanged();
    }

    #endregion
}

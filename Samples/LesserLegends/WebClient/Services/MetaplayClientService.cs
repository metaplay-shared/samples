using Game.Logic;
using Metaplay.Client;
using Metaplay.Core;
using Metaplay.Core.Client;
using Metaplay.Core.Message;
using Metaplay.Core.Model;
using Metaplay.Core.Player;
using Metaplay.Core.Session;
using Metaplay.Core.Tasks;
using Metaplay.Unity;
using Microsoft.AspNetCore.Components;
using WebClient.Testing;
using WebClientBase.Services;

namespace WebClient.Services;

/// <summary>
/// Game-specific Metaplay client service that manages the Metaplay client connection. Inherits connection
/// lifecycle management from <see cref="MetaplayClientServiceBase{TModel}"/>, implements the player model
/// client listener, owns the battle and Sea Chart sub-clients and tracks the search for a battle.
/// </summary>
public class MetaplayClientService : MetaplayClientServiceBase<PlayerModel>, IPlayerModelClientListener, IMetaplayConnectionService
{
    readonly BattleClient   _battleClient;
    readonly SeaChartClient _chartClient;

    /// <summary>The battle this client is in, if any.</summary>
    public BattleService Battle { get; }

    /// <summary>The Sea Chart: every online player and running battle. It has no chart in offline mode.</summary>
    public SeaChartService Chart { get; }

    /// <summary>
    /// The search for a battle, from the press of Play until the battle attaches. The home screen draws the search from
    /// it, and changes the hero, the island and the deck only while it allows (<see cref="SearchFlow.CanChangeLoadout"/>).
    /// </summary>
    public SearchFlow Search { get; } = new SearchFlow();

    /// <summary>
    /// The way into a battle that ended a search: the chart flies in to the island, and a cover hides the switch to the
    /// battle screen. The page keeps the home screen while it holds it (<see cref="BattleEntry.HoldsHome"/>).
    /// </summary>
    public BattleEntry Entry { get; } = new BattleEntry();

    /// <summary>
    /// Whether an attached battle is kept off the screen for now: while its partner is revealed, and then while its
    /// entrance holds the home screen.
    /// </summary>
    public bool HoldsBattleBack => Search.RevealsPartner || Entry.HoldsHome;

    /// <summary>Whether the home screen's Sea Chart is drawn in motion, so a battle's entrance can fly its camera in. The chart's view sets it.</summary>
    public bool ChartFlies { get; set; }

    /// <summary>The island of the battle attached now, once its muster has settled it.</summary>
    IslandId _battleIsland;

    /// <summary>The island of the battle that last left the session, until the home screen takes it to pull the chart back from.</summary>
    IslandId _leftIsland;

    /// <summary>
    /// How long each connection attempt, the first and every reconnect, keeps retrying before it gives up, from the
    /// page's <c>?connectTimeout=</c> in seconds, at most a day; null for the SDK's own
    /// (<see cref="ConnectionConfig.SessionConnectTimeout"/>). The browser tests shorten it to see a refused connection
    /// give up sooner.
    /// </summary>
    readonly TimeSpan? _connectTimeout;

    /// <summary>Carries a guest from a Safari tab into the installed web app (docs/design/installed-web-app.md).</summary>
    public GuestHandover Handover { get; }

    /// <summary>What the store app does with a client the server refuses as too old.</summary>
    readonly StoreAppUpdate _storeApp;

    /// <summary>The loss <see cref="ExpectUpdateOnReload"/> last told the live update of.</summary>
    ConnectionLostEvent? _lossTold;

    public MetaplayClientService(GuestHandover handover, StoreAppUpdate storeApp)
    {
        Handover = handover;
        _storeApp = storeApp;
        // The overlay reads the loss again once the app has said how it updates.
        _storeApp.OnChanged += NotifyStateChanged;
        OnStateChanged += ExpectUpdateOnReload;
        _ = _storeApp.StartAsync();
        _connectTimeout = StartQuery.ReadNumber("connectTimeout", value => value > 0 && value <= TimeSpan.FromDays(1).TotalSeconds) is double seconds
            ? TimeSpan.FromSeconds(seconds)
            : null;

        Battle = new BattleService();
        Battle.OnChanged += OnBattleChanged;
        _battleClient = new BattleClient(Battle);
        // The chart's changes repaint nothing here: the home screen's SeaChartView listens to them and sends them to
        // the 3D chart.
        Chart = new SeaChartService();
        _chartClient = new SeaChartClient(Chart);

        // A search that waits too long on the server gives up, a partner's reveal ends and leads into the battle's
        // entrance, and the entrance moves on.
        OnFrame += () =>
        {
            DateTime now       = DateTime.UtcNow;
            bool     revealing = Search.RevealsPartner;
            bool     changed   = Search.Tick(now);
            if (revealing && !Search.RevealsPartner && Battle.IsAttached)
                Entry.Start(ChartFlies, now);
            if (Entry.Tick(now) || changed)
                RequestRender();
        };

        // Lets the browser tests read this client's state (Testing/TestStateHook.cs).
        TestStateHook.Client = this;
    }

    void OnBattleChanged()
    {
        DateTime now = DateTime.UtcNow;
        if (Battle.IsAttached)
        {
            BattleModel model = Battle.LiveModel;
            _battleIsland = model.Island ?? _battleIsland;
            // A battle that ends a search enters with the partner's reveal, if it has a partner and was searched for
            // together, and then the entrance; a solo battle enters at once.
            if (Search.OnBattleAttached(hasPartner: model.Seats.Count > Battle.MySeats.Count, now) && !Search.RevealsPartner)
                Entry.Start(ChartFlies, now);
        }
        else
        {
            // The chart pulls back from the island only after the battle screen has been shown.
            bool battleShown = !HoldsBattleBack;
            Search.OnBattleDetached();
            Entry.Stop();
            if (_battleIsland != null && battleShown)
                _leftIsland = _battleIsland;
            _battleIsland = null;
        }
        RequestRender();
    }

    /// <summary>
    /// The island of the battle the player has just come back from, once: the home screen's chart pulls back out from
    /// it as the screen opens. Null when the home screen did not open from a battle.
    /// </summary>
    public IslandId TakeLeftIsland()
    {
        IslandId island = _leftIsland;
        _leftIsland = null;
        return island;
    }

    /// <summary>
    /// Create the Metaplay client, with the battle and Sea Chart sub-clients on their own client slots.
    /// </summary>
    protected override IMetaplayClient CreateClient()
    {
        ConnectionConfig? connectionConfig = _connectTimeout is TimeSpan timeout ? new ConnectionConfig { SessionConnectTimeout = timeout } : null;
        IMetaplayClient client = MetaplayClient.Create(
            connectionConfig: connectionConfig,
            additionalClients: new IMetaplaySubClient[] { _battleClient, _chartClient });
        MetaplaySDK.MessageDispatcher.AddListener<MatchmakingStatusUpdate>(OnMatchmakingStatus);
        return client;
    }

    /// <summary>Whether <see cref="StartAfterHandover"/> has run.</summary>
    bool _startRequested;

    /// <summary>
    /// Run the guest handover's exchange, then <see cref="MetaplayClientServiceBase{TPlayerModel}.Start"/>. The SDK reads
    /// the stored credential as the client is created, so an installed app's first launch can store the guest a Safari
    /// tab carried over before then, and the session logs in as it. Later calls do nothing. The pages call this in
    /// place of Start (<see cref="Components.GamePageBase"/>).
    /// </summary>
    public void StartAfterHandover()
    {
        if (_startRequested)
            return;
        _startRequested = true;
        _ = StartAfterHandoverAsync();
    }

    async Task StartAfterHandoverAsync()
    {
        try
        {
            // The credential store is in the blob store, which the SDK initializes only as the client starts.
            AtomicBlobStore.Initialize(MetaplayCore.Options.ProjectId);
            await Handover.ExchangeBeforeStartAsync();
        }
        catch (Exception ex)
        {
            // The client starts regardless: the handover is optional.
            Console.WriteLine($"[{nameof(MetaplayClientService)}] The guest handover failed: {ex}");
        }
        Start();
    }

    /// <summary>
    /// The loss the connection overlay (WebClientBase) shows, which it reads through
    /// <see cref="IMetaplayConnectionService"/>: every loss but one the store app's own dialog shows
    /// (<see cref="StoreAppUpdate.TakesLoss"/>, Components/StoreUpdateDialog.razor).
    /// </summary>
    /// <remarks>Components/StoreUpdateDialog.razor is in GameLayout, so a page on another layout shows neither.</remarks>
    ConnectionLostEvent? IMetaplayConnectionService.ConnectionLost => _storeApp.TakesLoss(ConnectionLost) ? null : ConnectionLost;

    /// <summary>
    /// For a loss whose Reload runs the store app's live update, tell the live update to find a newer client
    /// (<see cref="StoreAppUpdate.ReloadUpdates"/>).
    /// </summary>
    void ExpectUpdateOnReload()
    {
        ConnectionLostEvent? lost = ConnectionLost;
        if (lost == _lossTold || !_storeApp.ReloadUpdates(lost))
            return;
        _lossTold = lost;
        _ = _storeApp.ExpectUpdateAsync();
    }

    /// <summary>The screens render when something changed, not every frame; the board draws itself in WebGL.</summary>
    protected override bool RenderEveryFrame => false;

    /// <summary>
    /// Execute a player action after the current event handler: it is queued (<see cref="RunInOrder"/>), and returns null
    /// at once. The SDK sends the action to the server at the start of the next frame. A request whose meaning depends
    /// on the actions before it sends them first (<see cref="SendAfterActions"/>).
    /// </summary>
    public override MetaActionResult? ExecuteAction(PlayerActionBase action)
    {
        RunInOrder(() =>
        {
            base.ExecuteAction(action);
            RequestRender();
        });
        return null;
    }

    /// <summary>The last of the work <see cref="RunInOrder"/> has queued.</summary>
    Task _queued = Task.CompletedTask;

    /// <summary>
    /// Run <paramref name="work"/> after the current event handler, and after all the work queued before it. The SDK's
    /// main-thread scheduler in the browser is the thread pool's, which does not promise to run work in the order it was
    /// queued, so each piece runs as a continuation of the one before. A piece that throws is logged, and does not stop
    /// the ones after it.
    /// </summary>
    void RunInOrder(Action work)
        => _queued = _queued.ContinueWith(_ =>
        {
            try
            {
                work();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[{nameof(MetaplayClientService)}] Queued work failed: {ex}");
            }
        }, CancellationToken.None, TaskContinuationOptions.None, MetaTask.MainScheduler);

    /// <summary>Whether an action would succeed against the player model as it stands. Used to enable controls.</summary>
    public bool CanExecute(PlayerActionBase action)
        => Session?.PlayerContext?.DryExecuteAction(action).IsSuccess ?? false;

    /// <summary>Execute a player action if it would succeed now (<see cref="CanExecute"/>). Returns whether it was executed.</summary>
    public bool TryExecuteAction(PlayerActionBase action)
    {
        if (!CanExecute(action))
            return false;
        ExecuteAction(action);
        return true;
    }

    /// <summary>
    /// Called when a session has started. Wire up the client listener, and arm the guest handover in a tab that can
    /// install the game.
    /// </summary>
    protected override void OnSessionStarted(MetaplaySession session)
    {
        PlayerModel? playerModel = session.PlayerContext.Model as PlayerModel;
        if (playerModel != null)
            playerModel.ClientListener = this;
        Search.OnSessionStarted();
        Entry.Stop();
        Handover.SessionPlayer = playerModel?.PlayerId.ToString();
        _ = Handover.ArmAsync(deliberate: false);
    }

    protected override void OnSessionEnded(ConnectionLostEvent connectionLost)
    {
        Handover.SessionPlayer = null;
    }

    #region Matchmaking

    /// <summary>
    /// Ask the server for a battle: through the co-op queue, or solo with the CPU sidekick. <paramref name="island"/>
    /// is the island to ask for, or null for any. A co-op search waits in the queue's lane the
    /// page's <c>?lane=</c> names, which only the browser tests set (<see cref="MatchmakingEnterRequest.Lane"/>). The
    /// press shows the search at once, and is ignored while a search is up.
    /// </summary>
    public void FindBattle(bool solo, IslandId island = null)
    {
        if (!Search.Press(solo, DateTime.UtcNow))
            return;
        // The server builds the battle's seat from the hero, the island and the deck as its model has them, so the
        // actions that changed them reach it first.
        SendAfterActions(new MatchmakingEnterRequest(solo, island, StartPage.Query.Get("lane")));
        RequestRender();
    }

    public void CancelSearch()
    {
        if (!Search.Cancel(DateTime.UtcNow))
            return;
        // Queued in order, so the cancel never overtakes the request it cancels.
        RunInOrder(() => MetaplaySDK.MessageDispatcher.SendMessage(new MatchmakingCancelRequest()));
        RequestRender();
    }

    /// <summary>Start the searching battle now, with the sidekick in the second seat.</summary>
    public void StartSearchNow()
    {
        if (!Search.StartNow(DateTime.UtcNow))
            return;
        // Queued in order, so the request never overtakes the search it starts.
        RunInOrder(() => MetaplaySDK.MessageDispatcher.SendMessage(new MatchmakingStartNowRequest()));
        RequestRender();
    }

    /// <summary>The player has read a failed search's message.</summary>
    public void AcknowledgeSearchFailure()
    {
        Search.AcknowledgeFailure();
        RequestRender();
    }

    /// <summary>
    /// Send a message to the player actor after every player action executed before it. An action is queued
    /// (<see cref="ExecuteAction"/>), and the SDK sends executed actions at the start of the next frame, while a message
    /// is queued for sending at once. Queued behind the actions, this sends them before the message, as the SDK's own
    /// <c>NftClient</c> does.
    /// </summary>
    void SendAfterActions(MetaMessage message)
    {
        RunInOrder(() =>
        {
            Session?.PlayerContext?.FlushActions();
            MetaplaySDK.MessageDispatcher.SendMessage(message);
        });
    }

    void OnMatchmakingStatus(MatchmakingStatusUpdate update)
    {
        DateTime now = DateTime.UtcNow;
        switch (update.State)
        {
            case MatchmakingState.Searching: Search.OnSearching(update.WaitBound.ToTimeSpan(), now); break;
            case MatchmakingState.Found:     Search.OnFound(Battle.IsAttached, now);                break;
            case MatchmakingState.Idle:      Search.OnIdle();                                       break;
            case MatchmakingState.Failed:    Search.OnFailed();                                     break;
        }
        RequestRender();
    }

    #endregion

    #region Model client listeners

    // A change the model makes outside a client action, such as a recorded battle, reaches the screens only
    // through these.
    void IPlayerModelClientListener.OnPlayerChanged() => RequestRender();

    void IPlayerModelClientListener.OnBattleRecorded(BattleRecord record) => RequestRender();

    #endregion
}

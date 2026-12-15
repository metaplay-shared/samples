using Game.Logic;
using Metaplay.Client;
using Metaplay.Core;
using Metaplay.Core.Client;
using Metaplay.Core.Message;
using Metaplay.Core.Model;
using Metaplay.Core.Player;
using Metaplay.Core.MultiplayerEntity;
using Metaplay.Core.Session;
using Metaplay.Unity;
using WebClientBase.Services;
using ConnectionStatus = WebClientBase.Services.ConnectionStatus;

namespace WebClient.Services;

/// <summary>
/// Game-specific Metaplay client service that manages the Metaplay client connection.
/// It inherits the frames and the connection from <see cref="MetaplayClientServiceBase{TModel}"/>, which renders the UI on every
/// frame while connected.
/// On top of that, it:
/// <list type="bullet">
/// <item>is the player model's client listener;</item>
/// <item>holds the client of the world the player is in (<see cref="WorldClient"/>);</item>
/// <item>takes the player back into the world that their last session ended in (<see cref="Rejoining"/>);</item>
/// <item>chooses the screen to show (<see cref="Screen"/>);</item>
/// <item>fetches the world list.</item>
/// </list>
/// </summary>
public class MetaplayClientService : MetaplayClientServiceBase<PlayerModel>, IPlayerModelClientListener
{
    public MetaplayClientService()
    {
        WorldClient = new WorldClient();
        // This is the first of the listeners, so that every view that listens to the service sees the screen already chosen for the
        // new state.
        OnStateChanged += UpdateScreen;
        // Lets the page's script join a world, and the browser tests read this client's state (PageHooks.cs).
        PageHooks.Attach(this);
    }

    /// <summary>The client of the world the player is in. It lives for the whole app, across sessions.</summary>
    public WorldClient WorldClient { get; }

    /// <summary>
    /// The world to show (<see cref="WorldClient.ShownModel"/>), or null when the player is in none, or the world is still loading.
    /// <list type="bullet">
    /// <item>While the player is in a world, this is that world.</item>
    /// <item>Between sessions, it is the world the player was in when the session ended, so that the world stays on screen under
    /// the connection overlay while the client reconnects.
    /// A new session starts outside any world, and goes back into that world with a join of its own
    /// (<see cref="Rejoining"/>).</item>
    /// </list>
    /// Actions go to a world only while the player is in it (<see cref="EnqueueWorldAction"/>).
    /// </summary>
    public WorldModel? World => WorldClient.ShownModel;

    /// <summary>
    /// Why the last create or join didn't happen, or null if it hasn't failed.
    /// The reason is either what the server said (<see cref="WorldJoinFailed"/>), or <see cref="WorldJoinFailure.BelongingsAway"/> when
    /// the action itself refused the request because the player's belongings weren't all home.
    /// The next create or join clears it, and so does the start of a new session.
    /// </summary>
    public WorldJoinFailed? LastWorldJoinFailure { get; private set; }

    /// <summary>
    /// The world that this session is taking the player back into, or null.
    /// It is the world that the player's model names as the session starts (<see cref="PlayerModel.WorldToRejoin"/>), which is the
    /// world their last session ended in.
    /// It stays set until the player is in that world, with their own character in it, or the rejoin has failed.
    /// <para>
    /// Meanwhile, the client:
    /// <list type="number">
    /// <item>shows the rejoin screen (<see cref="GameScreen.Rejoining"/>);</item>
    /// <item>waits for the player's belongings to come home (<see cref="PlayerCustody.IsHome"/>);</item>
    /// <item>sends an ordinary join (<see cref="PlayerJoinWorld"/>), once (<see cref="UpdateRejoin"/>).</item>
    /// </list>
    /// The join clears the world from the model, whatever the world answers, so a rejoin that fails isn't tried again.
    /// If the session ends before the join is sent, the model still names the world, for the next session to try.
    /// </para>
    /// <para>
    /// There is never a rejoin in offline mode, which has no worlds.
    /// </para>
    /// </summary>
    public WorldToRejoin? Rejoining { get; private set; }

    /// <summary>Whether this session's rejoin (<see cref="Rejoining"/>) has sent its join.</summary>
    bool _rejoinJoinSent;

    /// <summary>
    /// This session's failed rejoin, for the note on the home view, or null.
    /// It has the world, and why the rejoin failed: what the server said (<see cref="WorldJoinFailed"/>).
    /// It is cleared together with <see cref="LastWorldJoinFailure"/>.
    /// </summary>
    public RejoinFailure? LastRejoinFailure { get; private set; }

    /// <summary>A rejoin that failed (<see cref="LastRejoinFailure"/>): the world, and why.</summary>
    public sealed record RejoinFailure(WorldToRejoin World, WorldJoinFailure Reason);

    /// <summary>Whether a create or join has been made whose outcome the client still waits for.</summary>
    bool _isWorldRequestMade;

    /// <summary>The world client's activation count when the waiting request was made.</summary>
    int _activationCountAtRequest;

    /// <summary>
    /// True from a create or join until the player is in a world, with their own character in it, or the server says it failed.
    /// Meanwhile the client shows the entering screen (<see cref="GameScreen.Entering"/>) in place of the home view, or the rejoin
    /// screen during a rejoin.
    /// <para>
    /// A new session forgets the request (<see cref="OnSessionStarted"/>).
    /// Once the client has entered the world, the player's character arrives (<see cref="IsArriving"/>) as soon as the world has
    /// accepted the player's check-in.
    /// </para>
    /// </summary>
    public bool IsWorldRequestPending => IsArriving || IsWorldRequestWaiting;

    /// <summary>
    /// Whether the client has entered a world whose model doesn't have the player's own character yet
    /// (<see cref="WorldClient.HasOwnCharacter"/>).
    /// Meanwhile the client shows the entering screen, or the rejoin screen (<see cref="WorldSlotPhase.Loading"/>).
    /// </summary>
    bool IsArriving => WorldClient.Phase == MultiplayerEntityClientPhase.EntityActive && !WorldClient.HasOwnCharacter;

    /// <summary>
    /// The name of the world that the player is on their way into, for the entering screen, or null while it isn't known.
    /// It is the name in the world list for a join, until the client has the world's model, and then the name in the model.
    /// For a create, it is known only from the model.
    /// </summary>
    public string? EnteringWorldName => WorldClient.Phase == MultiplayerEntityClientPhase.EntityActive
        ? WorldClient.Model.Name
        : WorldList?.FirstOrDefault(world => world.WorldId == _requestedWorldId)?.Name;

    /// <summary>The world that the last create or join asked for, or <see cref="EntityId.None"/> for a create.</summary>
    EntityId _requestedWorldId;

    /// <summary>
    /// Whether a create or join has had no outcome yet: no failure, and no world entered since the request was made.
    /// It counts world entries rather than comparing world ids, so that it also sees the player going back into the world they were
    /// in before.
    /// </summary>
    bool IsWorldRequestWaiting => _isWorldRequestMade && WorldClient.ActivationCount == _activationCountAtRequest;

    /// <summary>
    /// Whether to offer creating a world: only where the server lets this player run development actions, which
    /// creating one is.
    /// </summary>
    public bool CanCreateWorlds => PlayerModel?.CanRunDevelopmentActions ?? false;

    /// <summary>The world list as it last arrived, in list order, or null before the first list has arrived.</summary>
    public IReadOnlyList<WorldListEntry>? WorldList { get; private set; }

    /// <summary>True while a fetch of the world list is waiting for its list.</summary>
    public bool IsWorldListLoading { get; private set; }

    /// <summary>True when the last fetch of the world list failed.</summary>
    public bool IsWorldListUnavailable { get; private set; }

    /// <summary>The session the world list was last fetched in.</summary>
    MetaplaySession? _worldListSession;

    /// <summary>
    /// Creates the Metaplay client with the world sub-client, which the SDK attaches to whichever world the server associates with
    /// the sub-client's slot (<see cref="ClientSlotGame.World"/>).
    /// </summary>
    protected override IMetaplayClient CreateClient()
    {
        IMetaplayClient client = MetaplayClient.Create(
            // With the E2E suite's timings, the player's context flushes idle ticks sooner, so that the server compares checksums
            // sooner.
            createPlayerContext: ClientTimings.IsE2E
                ? (services, model, initialState, playerId, logicVersion, now) => new QuickFlushingPlayerContext(services, model, initialState, playerId, logicVersion, now)
                : null,
            additionalClients: new IMetaplaySubClient[] { WorldClient });
        SimulatedLatency.InstallFromPageUrl();
        SimulatedStall.InstallFromPageUrl();
        // The connection's message dispatcher exists once the client does, and lives across sessions.
        // These listen to messages that the player's actor sends outside any entity's timeline: the world list, and a create or join
        // that didn't happen.
        MetaplaySDK.MessageDispatcher.AddListener<WorldListAnswer>(OnWorldListAnswer);
        MetaplaySDK.MessageDispatcher.AddListener<WorldJoinFailed>(OnWorldJoinFailed);
        return client;
    }

    /// <summary>The SDK's player context, but flushing idle ticks every <see cref="ClientTimings.IdleFlushInterval"/>.</summary>
    sealed class QuickFlushingPlayerContext : DefaultPlayerClientContext
    {
        public QuickFlushingPlayerContext(IMetaplaySubClientServices services, IPlayerModelBase playerModel, SessionProtocol.InitialPlayerState initialPlayerState, EntityId playerId, int logicVersion, MetaTime startTime)
            : base(services, playerModel, initialPlayerState, playerId, logicVersion, startTime)
        {
        }

        protected override MetaDuration ActionFlushInterval => ClientTimings.IdleFlushInterval;
    }

    /// <summary>
    /// Called when a session has started, including after a reconnect.
    /// A new session always starts outside any world, so this starts taking the player back into the world that their last session
    /// ended in, if the player's model names one (<see cref="Rejoining"/>).
    /// </summary>
    protected override void OnSessionStarted(MetaplaySession session)
    {
        PlayerModel? playerModel = session.PlayerContext.Model as PlayerModel;
        if (playerModel != null)
            playerModel.ClientListener = this;

        // Forget any create or join from the previous session, because its outcome, if any, went with that session.
        ClearWorldRequest();
        Rejoining        = IsOfflineMode ? null : playerModel?.WorldToRejoin;
        _rejoinJoinSent  = false;
        if (Rejoining != null)
            Console.WriteLine($"[{GetType().Name}] The last session ended in {Rejoining}; taking the player back once their belongings are home");
        DevGrantFromUrl.RunOnce(session, playerModel);
        UpdateScreen();
    }

    /// <summary>
    /// The screen to show, as <see cref="GameScreenChooser"/> chooses it from the client's state (<see cref="UpdateScreen"/>).
    /// For example, out of a clearing, the home view shows only once all of the player's belongings are home; until then, the player
    /// is shown as leaving.
    /// It is the home view until the first update, which comes as the first session starts, outside any clearing.
    /// </summary>
    public GameScreen Screen { get; private set; } = GameScreen.Home;

    /// <summary>
    /// The name of the clearing that the player's belongings are still in, or on their way back from, as the player's custody has it
    /// (<see cref="PlayerCustody.WorldName"/>).
    /// It is null when the belongings are home, or the name isn't known.
    /// </summary>
    public string? CustodianWorldName => PlayerModel?.Custody is PlayerCustody { IsHome: false } custody ? custody.WorldName : null;

    /// <summary>
    /// Chooses the screen for the client's state now (<see cref="Screen"/>).
    /// Before that, it moves the session's rejoin on (<see cref="UpdateRejoin"/>).
    /// This runs as the service's first listener of every state change.
    /// </summary>
    void UpdateScreen()
    {
        PlayerModel? player = PlayerModel;
        if (player == null)
            return;

        WorldSlotPhase world;
        switch (WorldClient.Phase)
        {
            case MultiplayerEntityClientPhase.EntityActive:  world = IsArriving ? WorldSlotPhase.Loading : WorldSlotPhase.Active; break;
            case MultiplayerEntityClientPhase.LoadingEntity: world = WorldSlotPhase.Loading; break;
            case MultiplayerEntityClientPhase.NoEntity:      world = WorldSlotPhase.None;    break;
            default:
                // There is no session. Offline mode has no world slot at all.
                // Online, the client is between sessions, with the connection overlay over the screen.
                if (!IsOfflineMode)
                    return;
                world = WorldSlotPhase.None;
                break;
        }

        bool allHome = player.Custody.IsHome;
        UpdateRejoin(world, allHome);
        Screen = GameScreenChooser.Choose(world, allHome, rejoining: Rejoining != null, entering: IsWorldRequestPending);
    }

    /// <summary>
    /// Moves this session's rejoin on (<see cref="Rejoining"/>).
    /// <list type="bullet">
    /// <item>It sends the rejoin's join once the player's belongings are all home, while the session is connected and in no
    /// world.</item>
    /// <item>It ends the rejoin once the player is in a world, with their own character in it (<see cref="WorldSlotPhase.Active"/>).</item>
    /// </list>
    /// A join that the server refuses ends the rejoin when the refusal arrives (<see cref="OnWorldJoinFailed"/>).
    /// </summary>
    void UpdateRejoin(WorldSlotPhase world, bool allHome)
    {
        if (Rejoining == null)
            return;

        if (world == WorldSlotPhase.Active)
        {
            Console.WriteLine($"[{GetType().Name}] Back in {Rejoining}");
            Rejoining = null;
            return;
        }

        if (!_rejoinJoinSent && allHome && world == WorldSlotPhase.None && ConnectionStatus == ConnectionStatus.Connected)
        {
            Console.WriteLine($"[{GetType().Name}] The player's belongings are home; rejoining {Rejoining}");
            _rejoinJoinSent = true;
            SendWorldRequest(new PlayerJoinWorld(Rejoining.WorldId), Rejoining.WorldId);
        }
    }

    /// <summary>
    /// Ends the session's rejoin, which failed for <paramref name="reason"/>, so that the home view says so.
    /// </summary>
    void EndFailedRejoin(WorldJoinFailure reason)
    {
        Console.WriteLine($"[{GetType().Name}] Rejoining {Rejoining} failed: {reason}");
        LastRejoinFailure   = new RejoinFailure(Rejoining!, reason);
        Rejoining           = null;
        _isWorldRequestMade = false;
    }

    /// <summary>
    /// Creates a new world and joins it.
    /// This works only where development actions are allowed, and with the player's belongings all home.
    /// A <paramref name="playerLimitOverride"/> above 0 gives the world a player limit of its own.
    /// </summary>
    public void CreateWorld(int playerLimitOverride = 0) => RequestWorldChange(new PlayerCreateWorld(playerLimitOverride), EntityId.None);

    /// <summary>
    /// Joins the world with the given id. This works only with the player's belongings all home (<see cref="PlayerJoinWorld"/>).
    /// </summary>
    public void JoinWorld(EntityId worldId) => RequestWorldChange(new PlayerJoinWorld(worldId), worldId);

    /// <summary>Leaves the current world.</summary>
    public void LeaveWorld()
    {
        ClearWorldRequest();
        ExecuteAction(new PlayerLeaveWorld());
    }

    /// <summary>
    /// Sends <paramref name="action"/> to the world the player is in, if they are in one.
    /// The action is queued at once, between frames, and the SDK sends it at the start of the next frame.
    /// The server fills in the sender, and a refusal comes back through the world model's client listener
    /// (<see cref="WorldClient"/>).
    /// </summary>
    public void EnqueueWorldAction(WorldClientAction action)
    {
        if (WorldClient.Phase == MultiplayerEntityClientPhase.EntityActive)
            WorldClient.Context.EnqueueAction(action);
    }

    /// <summary>
    /// Sends a chat message to the world the player is in, if they are in one (<see cref="WorldSendChat"/>).
    /// A refusal comes back through the world model's client listener (<see cref="WorldClient.ChatRefused"/>).
    /// </summary>
    public void SendChat(string text)
    {
        if (WorldClient.Phase == MultiplayerEntityClientPhase.EntityActive)
            WorldClient.SendChat(text);
    }

    /// <summary>
    /// How long a name change waits for the server to set the name before the UI says it wasn't saved. The server
    /// sets it within a round trip, so this only matters when the request or its answer is lost.
    /// </summary>
    public static readonly TimeSpan NameChangeTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Asks the server to rename the player to <paramref name="newName"/>, which must be trimmed and pass
    /// <see cref="PlayerNames.Check"/>, and waits until the player's model has the new name.
    /// The SDK's <see cref="Metaplay.Core.Player.PlayerChangeOwnNameRequest"/> has no answer: the server sets a name it accepts with
    /// an action that the client gets, and ignores a name it refuses.
    /// So the result is true once the model has the name, and false if there is no session to send the request in, or the name
    /// hasn't arrived within <see cref="NameChangeTimeout"/>.
    /// </summary>
    public async Task<bool> ChangePlayerNameAsync(string newName)
    {
        bool sent = ConnectionStatus == ConnectionStatus.Connected
            && MetaplaySDK.MessageDispatcher.SendMessage(new Metaplay.Core.Player.PlayerChangeOwnNameRequest(newName));
        if (!sent)
            return false;

        DateTime giveUpAt = DateTime.UtcNow + NameChangeTimeout;
        while (PlayerModel?.PlayerName != newName)
        {
            if (DateTime.UtcNow > giveUpAt)
                return false;
            await Task.Delay(100);
        }
        return true;
    }

    /// <summary>Hides the note about a failed join or rejoin.</summary>
    public void DismissWorldNotes()
    {
        LastWorldJoinFailure = null;
        LastRejoinFailure    = null;
        NotifyStateChanged();
    }

    /// <summary>Whether the world list is due a fetch because none has been made in this session.</summary>
    public bool IsWorldListStale => !IsOfflineMode && Session != null && _worldListSession != Session;

    /// <summary>
    /// Fetches the world list from the server, unless a fetch is already waiting in this session.
    /// The list lands in <see cref="WorldList"/>, and the UI is told when it does (<see cref="OnWorldListAnswer"/>).
    /// <para>
    /// The fetch is a player action (<see cref="PlayerRequestWorldList"/>), which the SDK sends to the server at the start of the next
    /// frame, and the player's actor sends the list in a message of its own (<see cref="WorldListAnswer"/>).
    /// The action runs on the client first, so a refusal is known at once: the list is then unavailable, and nothing is sent.
    /// </para>
    /// <para>
    /// Within a session, the list always comes: the player's actor answers every fetch, with the list or with the list being
    /// unavailable, and a session that resumes after a dropped connection gets again what didn't reach the client.
    /// A fetch still waiting when the session ends never gets its list, so the next session doesn't wait for it, and fetches afresh.
    /// </para>
    /// </summary>
    public void RefreshWorldList()
    {
        if (IsOfflineMode || ConnectionStatus != ConnectionStatus.Connected || (IsWorldListLoading && !IsWorldListStale))
            return;

        _worldListSession = Session;
        // The action is refused unless all of the player's belongings are home, which the home view waits for before it shows the list.
        MetaActionResult? result = ExecuteAction(new PlayerRequestWorldList());
        IsWorldListLoading = result == MetaActionResult.Success;
        if (!IsWorldListLoading)
        {
            Console.WriteLine($"[{GetType().Name}] Asking for the world list was refused: {result?.ToString() ?? "no session"}");
            IsWorldListUnavailable = true;
        }
        NotifyStateChanged();
    }

    /// <summary>
    /// Call this when the home view opens the world list.
    /// It forgets the list shown before, because that list predates whatever the player has done in a clearing since.
    /// Then it fetches the list afresh, even if a fetch is already waiting.
    /// </summary>
    public void OpenWorldList()
    {
        WorldList              = null;
        IsWorldListLoading     = false;
        IsWorldListUnavailable = false;
        RefreshWorldList();
    }

    /// <summary>
    /// Called when a world list arrives.
    /// The client takes each list as it comes, without matching it to a fetch.
    /// That is fine, because at most one fetch waits at a time, and the only overlap is a fetch still on its way when the home view
    /// opens the list again: its list comes within moments, before the player can have changed anything that it shows.
    /// </summary>
    void OnWorldListAnswer(WorldListAnswer answer)
    {
        IsWorldListUnavailable = !answer.IsAvailable;
        if (answer.IsAvailable)
            WorldList = answer.Worlds;
        IsWorldListLoading = false;
        NotifyStateChanged();
    }

    /// <summary>
    /// Sends a create or join that the player asked for (<see cref="SendWorldRequest"/>), and tells the UI at once.
    /// It replaces any rejoin under way (<see cref="Rejoining"/>).
    /// Only the page's script can ask for a create or join during a rejoin, because the UI offers none then
    /// (<see cref="PageHooks"/>).
    /// </summary>
    void RequestWorldChange(PlayerAction action, EntityId worldId)
    {
        Rejoining = null;
        SendWorldRequest(action, worldId);
        NotifyStateChanged();
    }

    /// <summary>
    /// Sends a create or join (<paramref name="action"/>) for <paramref name="worldId"/>, or for <see cref="EntityId.None"/> for a
    /// new world, and waits for its outcome (<see cref="IsWorldRequestPending"/>).
    /// </summary>
    void SendWorldRequest(PlayerAction action, EntityId worldId)
    {
        LastWorldJoinFailure      = null;
        LastRejoinFailure         = null;
        _isWorldRequestMade       = true;
        _activationCountAtRequest = WorldClient.ActivationCount;
        _requestedWorldId         = worldId;
        // If the action refuses the request because the player's belongings aren't all home, the request never reaches the server.
        // So it fails here at once, in the same way as a failure that the server sent.
        if (ExecuteAction(action) == ActionResults.BelongingsAway)
            OnWorldJoinFailed(new WorldJoinFailed(worldId, WorldJoinFailure.BelongingsAway, worldName: null));
    }

    void ClearWorldRequest()
    {
        LastWorldJoinFailure = null;
        LastRejoinFailure    = null;
        _isWorldRequestMade  = false;
    }

    /// <summary>
    /// Called when a create or join didn't happen.
    /// The note on the home view says why.
    /// </summary>
    void OnWorldJoinFailed(WorldJoinFailed message)
    {
        // A rejoin under way that has sent its join has failed, and the note says so in its own words.
        if (Rejoining != null && _rejoinJoinSent)
            EndFailedRejoin(message.Reason);
        LastWorldJoinFailure = message;
        _isWorldRequestMade  = false;
        NotifyStateChanged();

        // What the list said about the world was out of date, so fetch the list again.
        // Not when the player's belongings weren't home, though: that says nothing about the world, and the action that asks for the
        // list is refused until the belongings are home.
        if (message.Reason != WorldJoinFailure.BelongingsAway)
            RefreshWorldList();
    }
}

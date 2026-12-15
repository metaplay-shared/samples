using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Client;
using Metaplay.Core.Config;
using Metaplay.Core.Message;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using Metaplay.Core.MultiplayerEntity;
using Metaplay.Core.MultiplayerEntity.Messages;
using Metaplay.Unity;
using System.Diagnostics;

namespace WebClient.Services;

/// <summary>
/// The client side of the world the player is in.
/// The server associates that world with <see cref="ClientSlotGame.World"/>, and the SDK attaches this client to it.
/// The client then holds a copy of the <see cref="WorldModel"/>, which the world's actions keep up to date.
/// The copy includes the player's own belongings that the world has in custody, as member private state
/// (<see cref="CustodyRules"/>).
/// </summary>
public partial class WorldClient : MultiplayerEntityClientBase<WorldModel, WorldClientContext>
{
    public override ClientSlot ClientSlot => ClientSlotGame.World;

    public WorldClient()
    {
        SetClientListeners(model => ((WorldModel)model).ClientListener = this);
    }

    /// <summary>
    /// How many times this client has entered a world, counting every entry, including entering the same world again.
    /// It is a counter rather than an event, so that a caller can tell whether an entry has happened since a given moment.
    /// </summary>
    public int ActivationCount { get; private set; }

    /// <summary>
    /// Whether the client is in a world whose model has the player's own character.
    /// The world lets the character arrive only once it has accepted the player's check-in, so a client that has entered a world can have
    /// its model for a while before the character is in it.
    /// </summary>
    public bool HasOwnCharacter => Phase == MultiplayerEntityClientPhase.EntityActive && Model.Characters.ContainsKey(_playerId);

    /// <summary>
    /// How many times the world's model has changed or been replaced: once for each frame in which ticks or actions ran on it, and
    /// once for each new model. A view that draws the world compares it to tell whether there is anything new to draw.
    /// </summary>
    public int ModelUpdateCount { get; private set; }

    public override void OnAdvancedOnTimeline()
    {
        ModelUpdateCount++;
        base.OnAdvancedOnTimeline();
    }

    /// <summary>
    /// The world's model to show, or null.
    /// <list type="bullet">
    /// <item>While the client is in a world, this is the active model.</item>
    /// <item>Between sessions, it is the model of the world the client was in when the session ended, with the player's character in
    /// it. So the world stays on screen, as it was then, under the connection overlay while the client reconnects.</item>
    /// </list>
    /// A new session starts outside any world, so it has no model to show until the player joins one.
    /// </summary>
    public WorldModel? ShownModel => Phase switch
    {
        MultiplayerEntityClientPhase.EntityActive => Model,
        MultiplayerEntityClientPhase.NoSession    => _modelAtSessionEnd,
        _                                         => null,
    };

    /// <summary>The world's model when the last session ended, if the client was in a world then, with the player's character in it.</summary>
    WorldModel? _modelAtSessionEnd;

    /// <summary>
    /// The drawing time of <see cref="ShownModel"/> in this frame.
    /// In a world, it is the context's drawing time (<see cref="WorldClientContext.DrawingTime"/>).
    /// Between sessions, it is the drawing time when the session ended, so that the world stays as it was drawn then.
    /// </summary>
    public MetaTime DrawingTime => Context?.DrawingTime ?? _drawingTimeAtSessionEnd ?? ShownModel?.CurrentTime ?? MetaTime.Epoch;

    /// <summary>The drawing time when the last session ended, kept with <see cref="_modelAtSessionEnd"/>.</summary>
    MetaTime? _drawingTimeAtSessionEnd;

    public override void OnSessionStart(SessionProtocol.SessionStartSuccess successMessage, ClientSessionStartResources sessionStartResources)
    {
        _modelAtSessionEnd       = null;
        _drawingTimeAtSessionEnd = null;
        base.OnSessionStart(successMessage, sessionStartResources);
    }

    public override void OnSessionStop()
    {
        // Keep the model before the base lets go of it, if the player's character was in it.
        bool inWorld = HasOwnCharacter;
        _modelAtSessionEnd       = inWorld ? Model : null;
        _drawingTimeAtSessionEnd = inWorld ? Context?.DrawingTime : null;
        base.OnSessionStop();
    }

    protected override WorldClientContext CreateActiveModelContext(EntityInitialState state, ISharedGameConfig gameConfig) =>
        new WorldClientContext(DefaultInitArgs(DefaultDeserializeModel(state.State, gameConfig), state));

    protected override void OnActivatingModel()
    {
        base.OnActivatingModel();
        ActivationCount++;
        ModelUpdateCount++;
    }

    /// <summary>Sends a chat message to the world (<see cref="WorldSendChat"/>).</summary>
    public void SendChat(string text) => _entityMessageDispatcher.SendMessage(new WorldSendChat(text));
}

/// <summary>
/// The world client's context.
/// It plays out each of the world's updates as soon as it arrives (<see cref="ClientPlaybackMode.Instant"/>), and computes the
/// drawing time once per frame (<see cref="DrawingTime"/>), extrapolating between updates.
/// <para>
/// The SDK's <see cref="ClientPlaybackMode.Smooth"/> would pace the ticks out instead, but it expects an update every tick, and the
/// world sends its ticks only once a second when nothing happens.
/// </para>
/// </summary>
public class WorldClientContext : MultiplayerEntityClientContext<WorldModel>
{
    /// <summary>The real-time clock for <see cref="WorldDrawingTime"/>. It must be monotonic, which the wall clock isn't.</summary>
    static readonly Stopwatch Clock = Stopwatch.StartNew();

    readonly WorldDrawingTime _drawing = new WorldDrawingTime(
        holdAfter:     ClientTimings.WorldSendInterval + ClientTimings.DrawingHoldMargin,
        maxRateChange: ClientTimings.DrawingMaxRateChange,
        catchUpTime:   ClientTimings.DrawingCatchUpTime,
        jumpOver:      ClientTimings.DrawingJumpOver);

    /// <summary>
    /// The newest tick that the server has reported so far, which may be ahead of the model's tick while updates wait to be played
    /// out.
    /// </summary>
    long _newestTick = -1;

    /// <summary>The drawing time worked out in this frame, or null before the first frame.</summary>
    MetaTime? _drawingTime;

    public WorldClientContext(ClientMultiplayerEntityContextInitArgs initArgs) : base(initArgs) { }

    protected override ClientPlaybackMode PlaybackMode => ClientPlaybackMode.Instant;

    /// <summary>
    /// The drawing time for this frame (<see cref="WorldDrawingTime"/>), the same for every view.
    /// Before the first frame has computed it, it is the model's time.
    /// It isn't held to the model's time: it can trail the model's time for a while after an update.
    /// </summary>
    public MetaTime DrawingTime => _drawingTime ?? CommittedModel.CurrentTime;

    public override void Update(MetaTime currentTime)
    {
        base.Update(currentTime);

        long nowMs      = Clock.ElapsedMilliseconds;
        long newestTick = GetLatestServerKnownTick();
        if (newestTick > _newestTick)
        {
            _newestTick = newestTick;
            _drawing.OnUpdateArrived(nowMs, ModelUtil.TimeAtTick(newestTick, CommittedModel.TimeAtFirstTick, CommittedModel.TicksPerSecond));
        }
        _drawingTime = _drawing.At(nowMs, CommittedModel.CurrentTime);
    }
}

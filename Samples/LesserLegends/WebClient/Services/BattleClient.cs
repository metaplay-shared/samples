using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Client;
using Metaplay.Core.Config;
using Metaplay.Core.MultiplayerEntity;
using Metaplay.Core.MultiplayerEntity.Messages;

namespace WebClient.Services;

/// <summary>
/// The client's attachment to one battle: the replicated model and the battle's entity channel. A new context
/// is created every time the battle becomes active on this session, so the channel listener is bound here,
/// before any buffered message is delivered.
/// </summary>
public class BattleClientContext : MultiplayerEntityClientContext<BattleModel>
{
    readonly BattleService _service;

    public BattleClientContext(ClientMultiplayerEntityContextInitArgs args, BattleService service) : base(args)
    {
        _service = service;
        _messageDispatcher.AddListener<BattleIntentRefused>(service.OnIntentRefused);
        _messageDispatcher.AddListener<BattleSignalNotice>(service.OnSignalNotice);
        _service.OnAttached(this, args.PlayerId);
    }

    protected override bool EnableDirectConnection => false;

    /// <summary>
    /// The battle's clock now: the model's time, advanced by how long ago its last tick was shown. Countdowns
    /// read this and never the device's clock, which can be wrong by minutes.
    /// </summary>
    public MetaTime ModelNow
    {
        get
        {
            MetaDuration tick      = MetaDuration.FromMilliseconds(1000 / CommittedModel.TicksPerSecond);
            MetaDuration sinceTick = MetaTime.Now - CurrentTickPresentationAt;
            if (sinceTick < MetaDuration.Zero)
                return CommittedModel.CurrentTime;
            return CommittedModel.CurrentTime + (sinceTick > tick ? tick : sinceTick);
        }
    }

    public void Send(MetaMessage message) => _messageDispatcher.SendMessage(message);

    public override void OnEntityDetached()
    {
        _service.OnDetached();
        base.OnEntityDetached();
    }
}

/// <summary>The sub-client that puts a battle on this session when the server associates the player with one.</summary>
public class BattleClient : MultiplayerEntityClientBase<BattleModel, BattleClientContext>
{
    readonly BattleService _service;

    public BattleClient(BattleService service)
    {
        _service = service;
    }

    public override ClientSlot ClientSlot => ClientSlotGame.Battle;

    protected override string LogChannelName => "battle";

    protected override BattleClientContext CreateActiveModelContext(EntityInitialState state, ISharedGameConfig gameConfig)
    {
        BattleModel model = DefaultDeserializeModel(state.State, gameConfig);
        return new BattleClientContext(DefaultInitArgs(model, state), _service);
    }
}

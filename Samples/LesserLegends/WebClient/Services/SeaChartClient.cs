using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Client;
using Metaplay.Core.Config;
using Metaplay.Core.MultiplayerEntity;
using Metaplay.Core.MultiplayerEntity.Messages;

namespace WebClient.Services;

/// <summary>
/// The client's copy of the Sea Chart and its entity channel. A new context is created every time the chart
/// becomes active on this session.
/// </summary>
public class SeaChartClientContext : MultiplayerEntityClientContext<SeaChartModel>
{
    readonly SeaChartService _service;

    public SeaChartClientContext(ClientMultiplayerEntityContextInitArgs args, SeaChartService service) : base(args)
    {
        _service = service;
        _service.OnAttached(this);
    }

    protected override bool EnableDirectConnection => false;

    /// <summary>
    /// The chart's clock now: the model's time, advanced by how long ago its last tick was shown on this device.
    /// The device's clock only measures the time since, so it may be wrong by any amount. The host sends its ticks
    /// a few seconds apart, and this runs on between them.
    /// </summary>
    public MetaTime ModelNow => CommittedModel.CurrentTime + (MetaTime.Now - CurrentTickPresentationAt);

    public override void OnEntityDetached()
    {
        _service.OnDetached(this);
        base.OnEntityDetached();
    }
}

/// <summary>The sub-client that holds the Sea Chart, which the server associates with every session.</summary>
public class SeaChartClient : MultiplayerEntityClientBase<SeaChartModel, SeaChartClientContext>
{
    readonly SeaChartService _service;

    public SeaChartClient(SeaChartService service)
    {
        _service = service;
    }

    public override ClientSlot ClientSlot => ClientSlotGame.SeaChart;

    protected override string LogChannelName => "seachart";

    protected override SeaChartClientContext CreateActiveModelContext(EntityInitialState state, ISharedGameConfig gameConfig)
    {
        SeaChartModel model = DefaultDeserializeModel(state.State, gameConfig);
        return new SeaChartClientContext(DefaultInitArgs(model, state), _service);
    }
}

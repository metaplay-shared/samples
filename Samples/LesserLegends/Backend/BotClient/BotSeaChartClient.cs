using Game.Logic;
using Metaplay.Core.Client;
using Metaplay.Core.Config;
using Metaplay.Core.MultiplayerEntity;
using Metaplay.Core.MultiplayerEntity.Messages;
using System;

namespace Game.BotClient
{
    /// <summary>The bot's copy of the Sea Chart. Bots read nothing from it; they hold it as every client does.</summary>
    public class BotSeaChartClientContext : MultiplayerEntityClientContext<SeaChartModel>
    {
        public BotSeaChartClientContext(ClientMultiplayerEntityContextInitArgs args) : base(args)
        {
        }

        protected override bool EnableDirectConnection => false;
    }

    public class BotSeaChartClient : MultiplayerEntityClientBase<SeaChartModel, BotSeaChartClientContext>
    {
        public override ClientSlot ClientSlot => ClientSlotGame.SeaChart;

        protected override string LogChannelName => "seachart";

        protected override BotSeaChartClientContext CreateActiveModelContext(EntityInitialState state, ISharedGameConfig gameConfig)
        {
            SeaChartModel model = DefaultDeserializeModel(state.State, gameConfig);
            return new BotSeaChartClientContext(DefaultInitArgs(model, state));
        }

        public override void OnTimelineUpdateFailed()
        {
            throw new InvalidOperationException($"The Sea Chart's timeline diverged from the server's for {Model?.EntityId}");
        }
    }
}

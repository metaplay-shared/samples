using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Message;
using Metaplay.Core.Player;
using WebClientBase.Integration;

namespace WebClient.Integration;

/// <summary>
/// The game's offline server. This stands in for <c>PlayerActor</c> in offline mode, so a server-side reaction
/// to a player action goes here as well as in <c>PlayerActor</c>. The game's battles run only on the server, so
/// offline mode covers the home and deck screens, and turns down every request for a battle.
/// </summary>
public class GameOfflineServer : BlazorOfflineServer, IPlayerModelServerListener
{
    protected override void SetSelfAsPlayerListener(IPlayerModelBase playerBase)
    {
        ((PlayerModel)playerBase).ServerListener = this;
    }

    protected override void HandleCustomMessage(MetaMessage msg)
    {
        switch (msg)
        {
            case MatchmakingEnterRequest:
                SendToClient(new MatchmakingStatusUpdate(MatchmakingState.Failed, MetaDuration.Zero));
                break;
            case MatchmakingCancelRequest:
            case MatchmakingStartNowRequest:
                SendToClient(new MatchmakingStatusUpdate(MatchmakingState.Idle, MetaDuration.Zero));
                break;
            default:
                base.HandleCustomMessage(msg);
                break;
        }
    }
}

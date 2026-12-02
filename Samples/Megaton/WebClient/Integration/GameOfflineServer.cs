using Game.Logic;
using Metaplay.Core.Player;
using WebClientBase.Integration;

namespace WebClient.Integration;

/// <summary>
/// The game's offline server. This stands in for <c>PlayerActor</c> in offline mode, so a server-side reaction
/// to a player action goes here as well as in <c>PlayerActor</c>.
/// <para>
/// The matchmaker and the match are server entities that offline mode does not host, so offline mode reaches the main
/// menu only, and the menu disables Play.
/// </para>
/// </summary>
public class GameOfflineServer : BlazorOfflineServer, IPlayerModelServerListener
{
    protected override void SetSelfAsPlayerListener(IPlayerModelBase playerBase)
    {
        ((PlayerModel)playerBase).ServerListener = this;
    }
}

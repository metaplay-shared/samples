using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Player;
using WebClientBase.Integration;

namespace WebClient.Integration;

/// <summary>
/// The game's offline server. This stands in for <c>PlayerActor</c> in offline mode, so a server-side reaction to a
/// player action goes here as well as in <c>PlayerActor</c>.
/// <para>
/// Offline mode has the player and nothing else.
/// A world is an entity of its own on the game server, so offline there are no worlds to create, join or leave, and none of
/// the player's belongings is ever checked in to one.
/// The reactions here answer the player's world actions in the same way as the player's actor answers them when no world can
/// be reached.
/// </para>
/// </summary>
public class GameOfflineServer : BlazorOfflineServer, IPlayerModelServerListener
{
    protected override void SetSelfAsPlayerListener(IPlayerModelBase playerBase)
    {
        ((PlayerModel)playerBase).ServerListener = this;
    }

    void IPlayerModelServerListener.CreateWorld(int playerLimitOverride) => RefuseWorld(EntityId.None);

    void IPlayerModelServerListener.JoinWorld(EntityId worldId) => RefuseWorld(worldId);

    // The player is never in a world offline.
    void IPlayerModelServerListener.LeaveWorld() { }

    // The client doesn't ask for the world list offline. If something did, the list would be unavailable, as when the player's actor
    // can't build it.
    void IPlayerModelServerListener.SendWorldList()
        => PostponeAction(() => SendToClient(new WorldListAnswer(isAvailable: false, new List<WorldListEntry>())));

    /// <summary>
    /// Tells the client that the world it asked to create or join (<see cref="EntityId.None"/> for a new one) can't be
    /// reached, with the same message that the player's actor sends then (<see cref="WorldJoinFailed"/>).
    /// The offline server runs on the client's own model, so this hook runs as the client executes the action.
    /// Like the player's actor, it answers only after the client has flushed the action.
    /// </summary>
    void RefuseWorld(EntityId worldId)
    {
        _log.Info("Offline mode has no worlds: refusing {WorldId}", worldId);
        PostponeAction(() => SendToClient(new WorldJoinFailed(worldId, WorldJoinFailure.Unavailable, worldName: null)));
    }
}

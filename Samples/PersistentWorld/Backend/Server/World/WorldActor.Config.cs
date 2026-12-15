using Game.Logic;
using Metaplay.Cloud.Entity;
using Metaplay.Core;
using Metaplay.Core.Message;
using Metaplay.Server;
using System.Linq;

namespace Game.Server.World
{
    /// <summary>
    /// The message that a world kicks its players' sessions with as it restarts onto a newly published game config
    /// (<see cref="WorldActor"/>'s <c>EndSessionsForRestart</c>).
    /// The session then ends with the SDK's <see cref="SessionForceTerminateReason.GameConfigUpdated"/> (<see cref="SessionActor"/>), so
    /// the player's client shows the SDK's maintenance message.
    /// </summary>
    [MetaMessage(MessageCodes.InternalWorldConfigRestartKick, MessageDirection.ServerInternal)]
    public class InternalWorldConfigRestartKick : MetaMessage
    {
        public static readonly InternalWorldConfigRestartKick Instance = new InternalWorldConfigRestartKick();
    }

    /// <summary>
    /// The world's actor's side of game config updates.
    /// A world runs with the baseline game config that was active when its actor started, while each player's session starts with the
    /// active config.
    /// So after a new config is published, a running world's config is older than its players'.
    /// <para>
    /// The world checks every few seconds whether it runs with another config than the active one, and if so, restarts onto the active one
    /// (<see cref="CheckConfig"/>).
    /// To restart, the world first ends the sessions of the players in it, with the SDK's "game config updated" reason
    /// (<see cref="EndSessionsForRestart"/>), and then saves and stops, with the SDK's normal shutdown.
    /// The players' clients show the SDK's maintenance message, and wait for the players to reconnect.
    /// The new session takes the player back into the world (<c>PlayerModel.WorldToRejoin</c>), which starts the world again with the
    /// active config.
    /// A restarted world runs with the active config, so it doesn't restart again until another config is published.
    /// </para>
    /// </summary>
    public sealed partial class WorldActor
    {
        [PeriodicTimerHandler(intervalSeconds: 5)]
        void CheckConfig()
        {
            MetaGuid active = GlobalStateProxyActor.ActiveGameConfig.Get().BaselineStaticGameConfigId;
            if (Model == null || IsShutdownEnqueued || active == _activeGameConfig.BaselineStaticGameConfigId)
                return;
            _log.Info("The active game config ({ActiveConfigId}) isn't the one the world runs with ({ConfigId}); restarting the world onto it, with {NumPlayers} players in it",
                active, _activeGameConfig.BaselineStaticGameConfigId, Model.Characters.Count);
            EndSessionsForRestart();
            RequestShutdown();
        }

        /// <summary>
        /// Ends the session of each player in the world, by kicking it with <see cref="InternalWorldConfigRestartKick"/>.
        /// The session then ends with the SDK's "game config updated" reason, rather than with the internal error.
        /// <para>
        /// The kicked players' belongings will be checked out according to the normal check-out protocol.
        /// The check-outs may not all be delivered before the actor stops.
        /// They are in the final save, and the world delivers them again when it next starts, at the latest when one of these players asks
        /// for its belongings, as their reconnecting sessions do.
        /// </para>
        /// </summary>
        void EndSessionsForRestart()
        {
            foreach (EntitySubscriber session in _subscribers.Values.ToList())
            {
                if (session.Topic != EntityTopic.Participant)
                    continue;
                KickSubscriber(session, InternalWorldConfigRestartKick.Instance);
            }
        }
    }
}

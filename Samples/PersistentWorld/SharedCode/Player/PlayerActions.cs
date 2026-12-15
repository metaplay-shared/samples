using Metaplay.Core;
using Metaplay.Core.Model;
using Metaplay.Core.Player;

namespace Game.Logic
{
    /// <summary>
    /// Game-specific player action base class, which attaches all game-specific actions to <see cref="PlayerModel"/>.
    /// </summary>
    public abstract class PlayerAction : PlayerActionCore<PlayerModel>
    {
    }

    /// <summary>
    /// The game's <see cref="PlayerSynchronizedServerActionCore{TModel}"/>: a "synchronized server action", which the server issues and
    /// which may change checksummed state.
    /// <seealso href="https://docs.metaplay.io/game-server-programming/custom-server-logic"/>
    /// </summary>
    public abstract class PlayerSynchronizedServerAction : PlayerSynchronizedServerActionCore<PlayerModel>
    {
    }

    /// <summary>
    /// Creates a new world, and joins the player to it.
    /// This is for development; for real players, operators create the worlds.
    /// The player's actor on the server does the work after the action has run (<see cref="IPlayerModelServerListener.CreateWorld"/>).
    /// </summary>
    [ModelAction(ActionCodes.PlayerCreateWorld)]
    [DevelopmentOnlyAction]
    public class PlayerCreateWorld : PlayerAction
    {
        public int PlayerLimitOverride { get; private set; }

        PlayerCreateWorld() { }

        public PlayerCreateWorld(int playerLimitOverride)
        {
            PlayerLimitOverride = playerLimitOverride;
        }

        public override MetaActionResult Execute(PlayerModel player, bool commit)
        {
            if (PlayerLimitOverride < 0)
                return ActionResults.InvalidPlayerLimit;
            if (!player.Custody.IsHome)
                return ActionResults.BelongingsAway;

            if (commit)
            {
                player.WorldToRejoin = null;
                player.ServerListener.CreateWorld(PlayerLimitOverride);
            }

            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// Joins the player to the world <see cref="WorldId"/>.
    /// The world decides on the server whether to let the player in (<see cref="IPlayerModelServerListener.JoinWorld"/>).
    /// <para>
    /// To join a world, the player must be "at home" (roughly: not in a world; see <see cref="PlayerCustody.IsHome"/>).
    /// </para>
    /// </summary>
    [ModelAction(ActionCodes.PlayerJoinWorld)]
    public class PlayerJoinWorld : PlayerAction
    {
        public EntityId WorldId { get; private set; }

        PlayerJoinWorld() { }

        public PlayerJoinWorld(EntityId worldId)
        {
            WorldId = worldId;
        }

        public override MetaActionResult Execute(PlayerModel player, bool commit)
        {
            if (!WorldId.IsOfKind(EntityKindGame.World))
                return ActionResults.InvalidWorldId;
            if (!player.Custody.IsHome)
                return ActionResults.BelongingsAway;

            if (commit)
            {
                player.WorldToRejoin = null;
                player.ServerListener.JoinWorld(WorldId);
            }

            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// Asks for the world list.
    /// The action changes nothing in the model: the player's actor on the server builds the list after the action has run, and sends
    /// it to the client (<see cref="IPlayerModelServerListener.SendWorldList"/>).
    /// <para>
    /// The list pins the worlds where the player owns allotments, and the player's model knows all of those only while all of its
    /// belongings are at home.
    /// So the action is refused unless they are (<see cref="PlayerCustody.IsHome"/>).
    /// That is fine, because the list is for choosing a world to join, and the player joins only when all of its belongings are at
    /// home.
    /// </para>
    /// <para>
    /// The client can run the action only after the action that brought the belongings home, and the server runs the player's actions
    /// in the order that the client ran them, so the server's model has the belongings at home too when it runs this one.
    /// </para>
    /// </summary>
    [ModelAction(ActionCodes.PlayerRequestWorldList)]
    public class PlayerRequestWorldList : PlayerAction
    {
        public override MetaActionResult Execute(PlayerModel player, bool commit)
        {
            if (!player.Custody.IsHome)
                return ActionResults.BelongingsAway;

            if (commit)
                player.ServerListener.SendWorldList();

            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// Leaves the current world, if the player is in one.
    /// </summary>
    [ModelAction(ActionCodes.PlayerLeaveWorld)]
    public class PlayerLeaveWorld : PlayerAction
    {
        public override MetaActionResult Execute(PlayerModel player, bool commit)
        {
            if (commit)
            {
                player.WorldToRejoin = null;
                player.ServerListener.LeaveWorld();
            }

            return MetaActionResult.Success;
        }
    }
}

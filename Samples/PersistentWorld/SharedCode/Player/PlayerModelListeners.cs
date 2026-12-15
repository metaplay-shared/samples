using Metaplay.Core;

namespace Game.Logic
{
    /// <summary>
    /// Hooks that the player's actor on the server implements to react to player actions, typically by talking to other entities.
    /// Actions call these only when committing, and the actor does the work after the action has run.
    /// </summary>
    public interface IPlayerModelServerListener
    {
        /// <summary>
        /// Creates a new world, and joins the player to it.
        /// The action calls this only when all of the player's belongings are at home (<see cref="PlayerCreateWorld"/>).
        /// </summary>
        void CreateWorld(int playerLimitOverride);

        /// <summary>
        /// Joins the player to the given world, which may refuse.
        /// The action calls this only when all of the player's belongings are at home (<see cref="PlayerJoinWorld"/>).
        /// </summary>
        void JoinWorld(EntityId worldId);

        /// <summary>Leaves the current world, if the player is in one.</summary>
        void LeaveWorld();

        /// <summary>
        /// Builds the world list, and sends it to the client (<see cref="WorldListAnswer"/>).
        /// The action calls this only when all of the player's belongings are at home (<see cref="PlayerRequestWorldList"/>).
        /// </summary>
        void SendWorldList();
    }

    /// <summary>
    /// Hooks the client can implement to react to model changes (typically to re-render the UI).
    /// It has none yet, because the web client draws the player's state from the model every frame, and what happens in a world comes
    /// through the world model's listener.
    /// </summary>
    public interface IPlayerModelClientListener
    {
    }

    /// <summary>
    /// A dummy no-op "server listener" used on the client.
    /// We use this rather than a null listener only so that listener calls don't need to guard against null.
    /// </summary>
    public class EmptyPlayerModelServerListener : IPlayerModelServerListener
    {
        public static readonly EmptyPlayerModelServerListener Instance = new EmptyPlayerModelServerListener();

        public void CreateWorld(int playerLimitOverride) { }
        public void JoinWorld(EntityId worldId) { }
        public void LeaveWorld() { }
        public void SendWorldList() { }
    }

    public class EmptyPlayerModelClientListener : IPlayerModelClientListener
    {
        public static readonly EmptyPlayerModelClientListener Instance = new EmptyPlayerModelClientListener();
    }
}

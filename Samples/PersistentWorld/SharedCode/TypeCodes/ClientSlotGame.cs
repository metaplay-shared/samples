using Metaplay.Core.Client;
using Metaplay.Core.Model;

namespace Game.Logic
{
    /// <summary>
    /// Registry for game-specific <see cref="ClientSlot"/> values. A ClientSlot identifies a multiplayer
    /// entity association on the client. Core slots use the low range (1-4), so the game's slots start at 20.
    /// </summary>
    [MetaSerializable]
    public class ClientSlotGame : ClientSlot
    {
        public ClientSlotGame(int id, string name) : base(id, name) { }

        /// <summary>The world the player is currently in. A player is in at most one world at a time.</summary>
        public static readonly ClientSlot World = new ClientSlotGame(20, nameof(World));
    }
}

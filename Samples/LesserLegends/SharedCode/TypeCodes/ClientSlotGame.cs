using Metaplay.Core.Client;
using Metaplay.Core.Model;

namespace Game.Logic
{
    /// <summary>
    /// Registry for game-specific <see cref="ClientSlot"/> values. A ClientSlot identifies a multiplayer
    /// entity association on the client. Core slots use the low range (1-4), so use higher values here.
    /// </summary>
    [MetaSerializable]
    public class ClientSlotGame : ClientSlot
    {
        /// <summary>The battle the player is currently in.</summary>
        public static readonly ClientSlot Battle = new ClientSlotGame(5, nameof(Battle));

        /// <summary>The Sea Chart, which every session holds.</summary>
        public static readonly ClientSlot SeaChart = new ClientSlotGame(6, nameof(SeaChart));

        public ClientSlotGame(int id, string name) : base(id, name) { }
    }
}

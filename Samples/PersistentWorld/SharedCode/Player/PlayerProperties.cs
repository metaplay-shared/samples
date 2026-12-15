using Metaplay.Core.Model;
using Metaplay.Core.Player;
using System;

namespace Game.Logic
{
    /// <summary>
    /// A player property for segments, offers and LiveOps targeting: how many items of one type the player has, in the inventory or
    /// worn, both at home and in a world's custody, as of the world's last save (<see cref="PlayerModel.CountAnywhere"/>).
    /// <para>
    /// It is evaluated on both the server and the client, from the player's model alone.
    /// So for the items that a world has in custody, it reads the player's mirror of what the world has in custody
    /// (<see cref="PlayerCustody.BelongingsMirror"/>), not the world itself.
    /// </para>
    /// </summary>
    [MetaSerializableDerived(1001)]
    public class PlayerPropertyItemCount : TypedPlayerPropertyId<long>
    {
        [MetaMember(1)] public ItemTypeId Item { get; private set; }

        PlayerPropertyItemCount() { }

        public PlayerPropertyItemCount(ItemTypeId item)
        {
            Item = item ?? throw new ArgumentNullException(nameof(item));
        }

        public override string DisplayName => $"Number of {Item} (at home and in a world's custody)";

        public override long GetTypedValueForPlayer(IPlayerModelBase player) => player is PlayerModel model && Item != null ? model.CountAnywhere(Item) : 0;

        public override string ToString() => $"{nameof(PlayerPropertyItemCount)}({Item})";
    }
}

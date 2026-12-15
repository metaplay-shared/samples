using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// A "ground item": a stack of items that a player has dropped on a tile of a world.
    /// Anyone who is allowed to (<see cref="GroundItemRules.IsAllowedToPickUp"/>) can pick it up, and a stack is always picked up whole.
    /// Several stacks can lie on the same tile.
    /// Ground items are part of the world's saved state, so they stay even when nobody is in the world.
    /// A stack on "open ground", meaning any tile that isn't part of an owned allotment, expires after a while
    /// (<see cref="GroundItemRules.ExpiresAt"/>).
    /// </summary>
    [MetaSerializable]
    public sealed class GroundItem
    {
        /// <summary>
        /// The stack's id, unique within its world. Ids are never reused (<see cref="WorldModel.NextGroundItemId"/>).
        /// </summary>
        [MetaMember(1)] public int        Id        { get; private set; }
        [MetaMember(2)] public ItemTypeId Type      { get; private set; }
        [MetaMember(3)] public int        Count     { get; private set; }
        [MetaMember(4)] public IntVector2 Tile      { get; private set; }

        /// <summary>
        /// The player who dropped the stack.
        /// They can always pick it up again, also from an allotment that someone else owns (<see cref="GroundItemRules.IsAllowedToPickUp"/>).
        /// </summary>
        [MetaMember(5)] public EntityId   DroppedBy { get; private set; }

        /// <summary>
        /// When the stack's expiry timer started, in world time.
        /// A stack on open ground expires <see cref="GlobalConfig.GroundItemLifetime"/> after this
        /// (<see cref="GroundItemRules.ExpiresAt"/>).
        /// <para>
        /// This is set when the stack is dropped, and set again when the allotment that the stack lies on is sold, and so stops having
        /// an owner (<see cref="AllotmentRules.OnSoldGround"/>).
        /// So a stack that has lain on an owned allotment for a long time doesn't expire the moment the allotment is sold.
        /// </para>
        /// </summary>
        [MetaMember(6)] public MetaTime   ExpiryCountsFrom { get; set; }

        GroundItem() { }

        public GroundItem(int id, ItemTypeId type, int count, IntVector2 tile, EntityId droppedBy, MetaTime droppedAt)
        {
            Id               = id;
            Type             = type;
            Count            = count;
            Tile             = tile;
            DroppedBy        = droppedBy;
            ExpiryCountsFrom = droppedAt;
        }
    }

    /// <summary>
    /// The rules about ground items: who may pick one up, and when one expires.
    /// Both depend on whether the stack lies on open ground, meaning any tile that isn't part of an owned allotment.
    /// A vacant allotment counts as open ground too, because the rules that protect what lies on an allotment apply only while
    /// someone owns it.
    /// Who owns the allotment that a stack lies on comes from <see cref="WorldModel.TryGetOwnerOfAllotmentAt"/>.
    /// </summary>
    public static class GroundItemRules
    {
        /// <summary>
        /// Returns whether <paramref name="playerId"/> may pick up <paramref name="item"/>.
        /// <list type="bullet">
        /// <item>On open ground, anyone may.</item>
        /// <item>On an owned allotment, the allotment's owner may, and so may the player who dropped the stack.</item>
        /// </list>
        /// So dropping an item onto your own allotment keeps it safe, and dropping it onto someone else's allotment gives it to them,
        /// while you can still take it back.
        /// </summary>
        public static bool IsAllowedToPickUp(WorldModel world, EntityId playerId, GroundItem item)
        {
            EntityId owner = world.TryGetOwnerOfAllotmentAt(item.Tile);
            if (owner == EntityId.None)
                return true;
            return item.DroppedBy == playerId || owner == playerId;
        }

        /// <summary>
        /// Returns when <paramref name="item"/> expires, or null if it never does.
        /// A stack on an owned allotment stays until someone picks it up.
        /// A stack on open ground lasts <see cref="GlobalConfig.GroundItemLifetime"/>, counted from when its expiry timer started
        /// (<see cref="GroundItem.ExpiryCountsFrom"/>).
        /// </summary>
        public static MetaTime? ExpiresAt(WorldModel world, GroundItem item)
        {
            if (world.TryGetOwnerOfAllotmentAt(item.Tile) != EntityId.None)
                return null;
            return item.ExpiryCountsFrom + world.SharedConfig.Global.GroundItemLifetime;
        }

        /// <summary>
        /// Returns whether <paramref name="item"/> has expired at <paramref name="at"/>.
        /// An expired stack counts as gone, even before the server removes it (<see cref="WorldRemoveExpiredGroundItems"/>).
        /// It still takes room on the ground (<see cref="GlobalConfig.MaxGroundItemsPerWorld"/>) until then.
        /// </summary>
        public static bool HasExpired(WorldModel world, GroundItem item, MetaTime at)
        {
            MetaTime? expiresAt = ExpiresAt(world, item);
            return expiresAt.HasValue && at >= expiresAt.Value;
        }

        /// <summary>
        /// Returns the ids of the stacks that have expired at <paramref name="at"/>, in the order that
        /// <see cref="WorldModel.GroundItems"/> keeps them.
        /// </summary>
        public static List<int> GetExpired(WorldModel world, MetaTime at)
        {
            List<int> expired = new List<int>();
            foreach (GroundItem item in world.GroundItems.Values)
            {
                if (HasExpired(world, item, at))
                    expired.Add(item.Id);
            }
            return expired;
        }
    }
}

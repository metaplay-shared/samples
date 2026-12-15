using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using System;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// Who owns one "allotment" of a world: a plot of land that a player can buy and then farm.
    /// This is the world's side of the ownership record (<see cref="WorldModel.AllotmentOwners"/>).
    /// The world's admission of players, and every rule about the allotment (who may pick up from it, plant on it and harvest from it),
    /// ask this side.
    /// </summary>
    [MetaSerializable]
    public sealed class AllotmentOwnership
    {
        [MetaMember(1)] public EntityId Owner     { get; private set; }

        /// <summary>
        /// The owner's name, as other players see it on the allotment.
        /// It is taken from the owner's character when they buy the allotment, and updated each time they arrive in the world.
        /// So when the owner changes their name, the allotment shows the new name from their next join, as their character does.
        /// </summary>
        [MetaMember(2)] public string   OwnerName { get; set; }

        /// <summary>When the owner bought the allotment, in the world's model time.</summary>
        [MetaMember(3)] public MetaTime BoughtAt  { get; private set; }

        AllotmentOwnership() { }

        public AllotmentOwnership(EntityId owner, string ownerName, MetaTime boughtAt)
        {
            Owner     = owner;
            OwnerName = ownerName;
            BoughtAt  = boughtAt;
        }
    }

    /// <summary>
    /// One allotment that the player owns: an entry in the player's side of the ownership record (<see cref="Belongings.Allotments"/>).
    /// Like the rest of the player's belongings, the record is at home, or in the custody of the world the player is in.
    /// <para>
    /// An allotment is identified by its world and its "label" (<see cref="AllotmentId"/>), which is how the map layout names it.
    /// The label doesn't depend on where the allotment is on the map.
    /// </para>
    /// <para>
    /// The world that has the allotment changes both sides of the record in one action (<see cref="WorldBuyAllotment"/>,
    /// <see cref="WorldSellAllotment"/>).
    /// It can, because the player buys or sells the allotment only while they are in that world, so the world has their side in custody.
    /// </para>
    /// </summary>
    [MetaSerializable]
    public sealed class OwnedAllotment : IEquatable<OwnedAllotment>
    {
        [MetaMember(1)] public EntityId    WorldId   { get; private set; }
        [MetaMember(2)] public AllotmentId Allotment { get; private set; }

        OwnedAllotment() { }

        public OwnedAllotment(EntityId worldId, AllotmentId allotment)
        {
            WorldId   = worldId;
            Allotment = allotment;
        }

        // Two entries are equal when they are the same place: the same world and the same label.
        // A label is a StringId, which is interned by its exact (ordinal, case-sensitive) value, so comparing references compares
        // labels case-sensitively. For example, "north" and "North" are two different allotments.
        public bool Equals(OwnedAllotment other) => other is not null && WorldId == other.WorldId && Allotment == other.Allotment;
        public override bool Equals(object obj) => obj is OwnedAllotment other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(WorldId, Allotment);
        public override string ToString() => $"{WorldId}/{Allotment}";
    }

    /// <summary>
    /// The rules about owning allotments: who can buy one and from where, and what happens to the things on an allotment when it is
    /// sold or bought.
    /// </summary>
    public static class AllotmentRules
    {
        /// <summary>
        /// Returns whether the player can buy the allotment at <paramref name="at"/>, or why not.
        /// <see cref="WorldBuyAllotment"/> asks this at the world's model time, and the client asks it at the world's drawing time.
        /// <para>
        /// For example, nobody may own the allotment yet, the player's character must be on it or next to it, and the player must have
        /// the price in coins.
        /// </para>
        /// <para>
        /// The limit on how many allotments a player owns is checked both per world and for the whole game.
        /// </para>
        /// </summary>
        public static MetaActionResult WhyNotBuy(WorldModel world, EntityId playerId, AllotmentId allotmentId, MetaTime at)
        {
            WorldCharacter character = world.Characters.GetValueOrDefault(playerId);
            if (character == null)
                return ActionResults.PlayerNotInWorld;
            if (allotmentId == null || !world.Layout.HasAllotment(allotmentId))
                return ActionResults.InvalidAllotment;
            if (world.TryGetAllotmentOwner(allotmentId) != EntityId.None)
                return ActionResults.AllotmentTaken;
            GlobalConfig global = world.SharedConfig.Global;
            if (world.CountAllotmentsOwnedBy(playerId) >= global.MaxAllotmentsPerPlayerPerWorld)
                return ActionResults.AlreadyOwnsAllotmentHere;
            if (!IsWithinReach(world, character, allotmentId, at))
                return ActionResults.AllotmentOutOfReach;
            int price = global.AllotmentPrice;

            // The custody is null only on another player's client, which can't see the buyer's belongings.
            // That client runs only purchases that the server has allowed, so it skips these checks, and the ones above pass there too.
            BelongingsInCustody custody = world.Custody.ByPlayer.GetValueOrDefault(playerId);
            if (custody != null)
            {
                // The game-wide count comes from the player's belongings in custody, which list the player's allotments in every world,
                // so the world checks this limit in the same step as the purchase.
                if (custody.Belongings.Allotments.Count >= global.MaxAllotmentsPerPlayer)
                    return ActionResults.TooManyAllotments;
                if (!custody.Belongings.Inventory.Has(world.SharedConfig.CoinType.Id, price))
                    return ActionResults.NotEnoughCoins;
            }
            return MetaActionResult.Success;
        }

        /// <summary>
        /// Returns whether the character is close enough to buy the allotment at <paramref name="at"/>: standing on one of its
        /// tiles, or on a tile next to one, diagonals included.
        /// </summary>
        public static bool IsWithinReach(WorldModel world, WorldCharacter character, AllotmentId allotmentId, MetaTime at)
        {
            MapLayoutInfo layout = world.Layout;
            if (allotmentId == null)
                return false;
            IntVector2 tile = PositionRules.TileOf(world, character, at);
            if (layout.TryGetAllotmentAt(tile) == allotmentId)
                return true;
            foreach (IntVector2 offset in PositionRules.Neighbours)
            {
                if (layout.TryGetAllotmentAt(tile + offset) == allotmentId)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Call this when the allotment has just been sold.
        /// <list type="bullet">
        /// <item>The stacks lying on it stay, but the allotment has no owner now, so they count as "open ground", where stacks
        /// expire after a while.
        /// Their expiry timers start again now (<see cref="GroundItem.ExpiryCountsFrom"/>), so that old stacks don't vanish the moment
        /// the allotment is sold.</item>
        /// <item>The crops on it are lost (<see cref="CropRules.ClearCropsOn"/>).</item>
        /// </list>
        /// </summary>
        public static void OnSoldGround(WorldModel world, AllotmentId allotmentId, MetaTime now)
        {
            MapLayoutInfo layout = world.Layout;
            foreach (GroundItem item in world.GroundItems.Values)
            {
                if (layout.TryGetAllotmentAt(item.Tile) == allotmentId)
                    item.ExpiryCountsFrom = now;
            }
            CropRules.ClearCropsOn(world, allotmentId);
        }

        /// <summary>
        /// Call this when the allotment is about to get an owner.
        /// Stacks on it that expired while it was vacant (open ground) count as gone already, even if the world hasn't removed them
        /// yet.
        /// This removes them now, before the owner is recorded.
        /// Otherwise they would come back, because an allotment with an owner keeps what lies on it for good.
        /// </summary>
        public static void RemoveExpiredStacksBeforePurchase(WorldModel world, AllotmentId allotmentId, MetaTime now)
        {
            MapLayoutInfo layout = world.Layout;
            List<int> expired = new List<int>();
            foreach (GroundItem item in world.GroundItems.Values)
            {
                if (layout.TryGetAllotmentAt(item.Tile) == allotmentId
                    && GroundItemRules.HasExpired(world, item, now))
                {
                    expired.Add(item.Id);
                }
            }
            foreach (int id in expired)
                world.GroundItems.Remove(id);
        }
    }
}

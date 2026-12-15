using Metaplay.Core;
using Metaplay.Core.Model;
using System;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// What a player carries: a count of items for each item type, coins included (<see cref="SharedGameConfig.CoinType"/>).
    /// It is part of the player's belongings (<see cref="Belongings.Inventory"/>), which go with the player from world to world.
    /// Counts never go below zero, and a type whose count reaches zero is removed, so <see cref="Items"/> lists only what the player
    /// has.
    /// Items that move together, such as a trader's goods, are an <see cref="ItemBundle"/> instead.
    /// </summary>
    [MetaSerializable]
    public class Inventory
    {
        /// <summary>How many items of each type the player has; every count is at least 1.</summary>
        [MetaMember(1)] public MetaDictionary<ItemTypeId, int> Items { get; private set; } = new MetaDictionary<ItemTypeId, int>();

        public Inventory() { }

        /// <summary>Returns whether the inventory has at least <paramref name="count"/> items of <paramref name="type"/>.</summary>
        public bool Has(ItemTypeId type, int count) => count >= 0 && Items.GetValueOrDefault(type) >= count;

        /// <summary>Returns whether the inventory has everything in <paramref name="bundle"/>.</summary>
        public bool HasAll(ItemBundle bundle)
        {
            foreach ((ItemTypeId type, int count) in bundle.Items)
            {
                if (!Has(type, count))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// The most items of one type that an inventory can hold.
        /// Adding more is refused (<see cref="CanAdd"/>), or the items that don't fit are lost (<see cref="AddUpToMax"/>).
        /// So no count can overflow, whatever comes in, such as the belongings that a check-out brings home.
        /// </summary>
        public const int MaxCount = 1_000_000_000;

        /// <summary>
        /// Returns whether <paramref name="count"/> more items of <paramref name="type"/> fit, up to <see cref="MaxCount"/>.
        /// </summary>
        public bool CanAdd(ItemTypeId type, int count) => count >= 0 && (long)Items.GetValueOrDefault(type) + count <= MaxCount;

        /// <summary>
        /// Adds <paramref name="count"/> items of <paramref name="type"/>.
        /// Throws if the count is below 1, or if the items don't fit (<see cref="CanAdd"/>).
        /// </summary>
        public void Add(ItemTypeId type, int count)
        {
            if (type == null)
                throw new ArgumentNullException(nameof(type));
            if (count < 1)
                throw new ArgumentOutOfRangeException(nameof(count), count, "Items are added one or more at a time");
            if (!CanAdd(type, count))
                throw new InvalidOperationException(FormattableString.Invariant($"Can't add {count} x {type} to {Items.GetValueOrDefault(type)}: at most {MaxCount} fit"));
            Items[type] = Items.GetValueOrDefault(type) + count;
        }

        /// <summary>
        /// Adds <paramref name="count"/> items of <paramref name="type"/>, but no more than <see cref="MaxCount"/> of that type in all.
        /// Returns how many didn't fit.
        /// </summary>
        public int AddUpToMax(ItemTypeId type, int count)
        {
            if (type == null || count < 1)
                return 0;
            int fits = (int)Math.Min(count, MaxCount - (long)Items.GetValueOrDefault(type));
            if (fits > 0)
                Add(type, fits);
            return count - Math.Max(fits, 0);
        }

        /// <summary>
        /// Removes <paramref name="count"/> items of <paramref name="type"/>.
        /// Throws if the count is below 1, or more than the inventory has.
        /// </summary>
        public void Remove(ItemTypeId type, int count)
        {
            if (count < 1)
                throw new ArgumentOutOfRangeException(nameof(count), count, "Items are removed one or more at a time");
            int held      = Items.GetValueOrDefault(type);
            int remaining = held - count;
            if (remaining < 0)
                throw new InvalidOperationException(FormattableString.Invariant($"Can't remove {count} x {type}: there are only {held}"));
            if (remaining == 0)
                Items.Remove(type);
            else
                Items[type] = remaining;
        }

        /// <summary>
        /// Removes everything in <paramref name="bundle"/>.
        /// Throws, and removes nothing, if the inventory doesn't have it all (<see cref="HasAll"/>).
        /// </summary>
        public void RemoveAll(ItemBundle bundle)
        {
            if (!HasAll(bundle))
                throw new InvalidOperationException($"Can't remove {bundle}: the inventory doesn't have it all");
            foreach ((ItemTypeId type, int count) in bundle.Items)
                Remove(type, count);
        }
    }
}

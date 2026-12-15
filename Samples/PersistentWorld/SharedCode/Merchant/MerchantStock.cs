using Metaplay.Core;
using Metaplay.Core.Model;
using System;

namespace Game.Logic
{
    /// <summary>
    /// The merchant's "stock" in one world (<see cref="WorldModel.MerchantStock"/>): how many items of each type players have sold to
    /// the merchant that other players haven't bought yet, for the merchant to sell second-hand.
    /// Only item types with a second-hand price go into it (<see cref="MerchantPriceInfo.SecondHandPrice"/>), and at most
    /// <see cref="GlobalConfig.MerchantStockMax"/> of each.
    /// <para>
    /// The stock changes only in two actions: a sale to the merchant adds to it (<see cref="WorldSellToMerchant"/>), and a second-hand
    /// purchase takes from it (<see cref="WorldBuySecondHandFromMerchant"/>).
    /// Each decides the change from the visible model and the action alone, so every copy of the world has the same stock.
    /// </para>
    /// </summary>
    [MetaSerializable]
    public sealed class MerchantStock
    {
        /// <summary>How many items of each type are in stock. An item type with none has no entry.</summary>
        [MetaMember(1)] public MetaDictionary<ItemTypeId, int> Counts { get; private set; } = new MetaDictionary<ItemTypeId, int>();

        /// <summary>
        /// Adds up to <paramref name="count"/> items of <paramref name="type"/>, but only as many as keep the stock of that type at most
        /// <paramref name="max"/>.
        /// Returns how many were added.
        /// </summary>
        public int AddUpTo(ItemTypeId type, int count, int max)
        {
            int held  = Counts.GetValueOrDefault(type);
            int added = Math.Max(0, Math.Min(count, max - held));
            if (added > 0)
                Counts[type] = held + added;
            return added;
        }

        /// <summary>
        /// Removes <paramref name="count"/> items of <paramref name="type"/> from the stock, if that many are in it.
        /// Returns whether it removed them.
        /// </summary>
        public bool TryRemove(ItemTypeId type, int count)
        {
            int held = Counts.GetValueOrDefault(type);
            if (count < 1 || held < count)
                return false;
            if (held == count)
                Counts.Remove(type);
            else
                Counts[type] = held - count;
            return true;
        }
    }
}

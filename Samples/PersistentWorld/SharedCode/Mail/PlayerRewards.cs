using Metaplay.Core.Forms;
using Metaplay.Core.Model;
using Metaplay.Core.Rewards;
using System;

namespace Game.Logic
{
    /// <summary>
    /// The base class of the game's rewards: the SDK's "MetaRewards" that are given to the player's model.
    /// An operator attaches rewards to an in-game mail on the LiveOps Dashboard, to one player or as a broadcast, and the player gets
    /// them when they claim the mail's attachments.
    /// The dashboard's mail form offers every class derived from this one.
    /// </summary>
    public abstract class PlayerReward : MetaPlayerReward<PlayerModel>
    {
    }

    /// <summary>
    /// A reward of <see cref="Count"/> items of one type, which go into the inventory at "home"
    /// (<see cref="PlayerModel.Belongings"/>).
    /// <para>
    /// The inventory holds at most <see cref="Inventory.MaxCount"/> items of a type, so the items that don't fit are lost, as when the
    /// belongings come home from a world (<see cref="Inventory.AddUpToMax"/>).
    /// An item type that the player's config doesn't have is not added at all, because no world would then accept the player's
    /// belongings.
    /// The dashboard's form lets the operator pick only the config's item types, but the admin API takes any id.
    /// A real game might rather refuse such a mail when it is sent.
    /// </para>
    /// </summary>
    [MetaSerializableDerived(1)]
    public class RewardItems : PlayerReward
    {
        [MetaFormDisplayProps("Item", DisplayHint = "The item type, from the game config's Items sheet. Coins and clothing are items too.")]
        [MetaValidateRequired]
        [MetaMember(1)] public ItemTypeId Item  { get; private set; }

        [MetaFormDisplayProps("Count", DisplayHint = "How many to give, at least 1.")]
        [MetaFormRange(1, Inventory.MaxCount, 1)]
        [MetaMember(2)] public int        Count { get; private set; } = 1;

        RewardItems() { }

        public RewardItems(ItemTypeId item, int count)
        {
            Item  = item;
            Count = count;
        }

        public override void Consume(PlayerModel player, IRewardSource source)
        {
            if (Item == null || !player.GameConfig.Items.ContainsKey(Item))
            {
                player.Log.Warning("A reward of {Count} x {Item} was not given, because the game config has no such item type", Count, Item);
                return;
            }

            int numLost = player.Belongings.Inventory.AddUpToMax(Item, Count);
            if (numLost > 0)
                player.Log.Warning("{NumLost} of a reward of {Count} x {Item} didn't fit in the inventory, and were lost", numLost, Count, Item);
        }

        public override string ToString() => FormattableString.Invariant($"{Count} x {Item}");
    }
}

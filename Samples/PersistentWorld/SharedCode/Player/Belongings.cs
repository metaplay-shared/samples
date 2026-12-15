using Metaplay.Core;
using Metaplay.Core.Model;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// The player's "belongings": everything of the player's that in-world features touch.
    /// That is their inventory with its coins, what they wear, the allotments they own, and the two times that those features count
    /// cooldowns from: the merchant's handout and the last dig.
    /// <para>
    /// A world has the belongings in custody while the player is in it (<see cref="CustodyRules"/>), so they live in several places:
    /// <list type="bullet">
    /// <item>At home, they are <see cref="PlayerModel.Belongings"/>.</item>
    /// <item>While a world has them in custody, they are <see cref="BelongingsInCustody.Belongings"/>, which in-world features change with
    /// world actions.
    /// Meanwhile, the player's model starts from a fresh, empty set, until the belongings come home.
    /// Anything that reaches home meanwhile goes into that set and stays there, and the belongings are merged into it when they come
    /// home (<see cref="MergeIn"/>).
    /// With the current client, that is only a development grant (<see cref="PlayerDevGrantItems"/>), or the items of a mail claimed
    /// by a modified client, because the client claims mail only at home.</item>
    /// <item>On the way, they are what the check-in and the check-out carry (<see cref="CheckIn.Belongings"/>,
    /// <see cref="CheckOut.Belongings"/>).</item>
    /// <item>The player's mirror of what the world has in custody is a copy of them (<see cref="PlayerCustody.BelongingsMirror"/>).</item>
    /// </list>
    /// </para>
    /// </summary>
    [MetaSerializable]
    public sealed class Belongings
    {
        /// <summary>
        /// The player's items, including coins (<see cref="SharedGameConfig.CoinType"/>), but not the garments they wear.
        /// At home, it can have items of any type, whatever the player's config makes of them.
        /// In a world, it has only types that the world's config has, because the world refuses a check-in that holds any other
        /// (<see cref="TryFindUnknownItemType"/>).
        /// </summary>
        [MetaMember(1)] public Inventory            Inventory        { get; private set; } = new Inventory();

        /// <summary>
        /// What the player's character wears, one garment per slot (<see cref="Game.Logic.Outfit"/>).
        /// A worn garment isn't in the <see cref="Inventory"/>.
        /// </summary>
        [MetaMember(2)] public Outfit               Outfit           { get; private set; } = new Outfit();

        /// <summary>
        /// The allotments that the player owns, in all worlds, each as a world and a label (<see cref="OwnedAllotment"/>).
        /// This is the player's side of the ownership record, which the world list and the game-wide limit on allotments rely on.
        /// </summary>
        [MetaMember(3)] public List<OwnedAllotment> Allotments       { get; private set; } = new List<OwnedAllotment>();

        /// <summary>
        /// When the player last claimed the merchant's handout, which the wait before the next handout counts from
        /// (<see cref="GlobalConfig.MerchantHandoutCooldown"/>).
        /// It is the epoch for a player who has never claimed one, so the wait doesn't hold them back.
        /// </summary>
        [MetaMember(4)] public MetaTime             HandoutClaimedAt { get; set; } = MetaTime.Epoch;

        /// <summary>
        /// When the player last dug for treasure, which the cooldown between digs counts from.
        /// It is the epoch for a player who has never dug, so the cooldown doesn't hold them back.
        /// </summary>
        [MetaMember(5)] public MetaTime             LastDigAt        { get; set; } = MetaTime.Epoch;

        public Belongings() { }

        /// <summary>Returns how many items of <paramref name="type"/> there are, in the inventory and worn.</summary>
        public long CountOf(ItemTypeId type)
        {
            long count = Inventory.Items.GetValueOrDefault(type);
            foreach (ItemTypeId worn in Outfit.Worn.Values)
            {
                if (worn == type)
                    count++;
            }
            return count;
        }

        /// <summary>
        /// Merges <paramref name="incoming"/> into these belongings, when belongings come home: with a check-out, a check-in that the world
        /// turned away, or an operator's release.
        /// It merges rather than replaces, so that what reached home while a world had the belongings in custody stays
        /// (<see cref="Belongings"/>):
        /// <list type="bullet">
        /// <item>The incoming items are added to the inventory, each type up to <see cref="Inventory.MaxCount"/>.</item>
        /// <item>The incoming garments are worn where the slot is free, and otherwise go into the inventory.</item>
        /// <item>Each of the two times becomes the later of the two values.</item>
        /// <item>Each incoming allotment is added, unless it is there already.</item>
        /// </list>
        /// Returns how many items didn't fit, which are lost.
        /// </summary>
        public int MergeIn(Belongings incoming)
        {
            int numLost = 0;
            foreach ((ItemTypeId type, int count) in incoming.Inventory.Items)
                numLost += Inventory.AddUpToMax(type, count);
            foreach ((ClothingSlotId slot, ItemTypeId item) in incoming.Outfit.Worn)
            {
                if (!Outfit.Worn.ContainsKey(slot))
                    Outfit.Worn[slot] = item;
                else
                    numLost += Inventory.AddUpToMax(item, 1);
            }
            HandoutClaimedAt = MetaTime.Max(HandoutClaimedAt, incoming.HandoutClaimedAt);
            LastDigAt        = MetaTime.Max(LastDigAt, incoming.LastDigAt);
            foreach (OwnedAllotment owned in incoming.Allotments)
            {
                if (!Allotments.Contains(owned))
                    Allotments.Add(owned);
            }
            return numLost;
        }

        /// <summary>
        /// Returns the first item type in these belongings that <paramref name="config"/> can't represent, or null if it can represent
        /// them all.
        /// The config can't represent:
        /// <list type="bullet">
        /// <item>an item in the inventory whose type the config doesn't have;</item>
        /// <item>a worn garment whose type the config doesn't have, or that the config doesn't let be worn in that slot.</item>
        /// </list>
        /// The inventory is checked first, and then the outfit.
        /// The other parts of the belongings, such as the allotments, don't depend on the config.
        /// <para>
        /// A world refuses a check-in whose belongings its config can't represent (<see cref="CustodyRules.DecideCheckIn"/>), so the
        /// belongings that a world has in custody only ever hold types that its config has.
        /// That way, the in-world features never meet an item type that they don't know.
        /// </para>
        /// </summary>
        public ItemTypeId TryFindUnknownItemType(SharedGameConfig config)
        {
            foreach (ItemTypeId type in Inventory.Items.Keys)
            {
                if (!config.Items.ContainsKey(type))
                    return type;
            }
            foreach ((ClothingSlotId slot, ItemTypeId worn) in Outfit.Worn)
            {
                if (worn == null)
                    continue;
                ItemInfo info = config.Items.GetValueOrDefault(worn);
                if (info == null || info.ClothingSlot == null || info.ClothingSlot.GetItem(config).Id != slot)
                    return worn;
            }
            return null;
        }

        /// <summary>
        /// Returns why the garment <paramref name="item"/> can't be put on from the inventory in <paramref name="slot"/>
        /// (<see cref="Wear"/>), or success if it can.
        /// It can't if, for example, the garment isn't in the inventory, or the garment taken off wouldn't fit back in.
        /// This doesn't look at the config, so check <see cref="ClothingRules.CheckGarment"/> first.
        /// </summary>
        public MetaActionResult WhyNotWear(ClothingSlotId slot, ItemTypeId item)
        {
            ItemTypeId worn = Outfit.Worn.GetValueOrDefault(slot);
            if (!Inventory.Has(item, 1))
                return ActionResults.NotEnoughItems;
            if (worn == item)
                return AppearanceResults.AlreadyWearing;
            if (worn != null && !Inventory.CanAdd(worn, 1))
                return ActionResults.InventoryFull;
            return MetaActionResult.Success;
        }

        /// <summary>
        /// Puts on the garment <paramref name="item"/> from the inventory, in <paramref name="slot"/>.
        /// The garment moves from the inventory into the outfit, and whatever was worn in that slot goes back into the inventory, so
        /// wearing a garment in an occupied slot swaps the two.
        /// Only call this after first checking that <see cref="WhyNotWear"/> allows it.
        /// </summary>
        public void Wear(ClothingSlotId slot, ItemTypeId item)
        {
            ItemTypeId worn = Outfit.Worn.GetValueOrDefault(slot);
            Inventory.Remove(item, 1);
            if (worn != null)
                Inventory.Add(worn, 1);
            Outfit.Worn[slot] = item;
        }

        /// <summary>
        /// Returns why the garment worn in <paramref name="slot"/> can't be taken off, back into the inventory (<see cref="TakeOff"/>),
        /// or success if it can.
        /// It can't if nothing is worn in the slot, or if the inventory already has <see cref="Inventory.MaxCount"/> of the garment.
        /// This doesn't look at the config, so check <see cref="ClothingRules.CheckSlot"/> first.
        /// </summary>
        public MetaActionResult WhyNotTakeOff(ClothingSlotId slot)
        {
            ItemTypeId worn = Outfit.Worn.GetValueOrDefault(slot);
            if (worn == null)
                return AppearanceResults.NothingWorn;
            if (!Inventory.CanAdd(worn, 1))
                return ActionResults.InventoryFull;
            return MetaActionResult.Success;
        }

        /// <summary>
        /// Takes off the garment worn in <paramref name="slot"/>, back into the inventory.
        /// Only call this after first checking that <see cref="WhyNotTakeOff"/> allows it.
        /// </summary>
        public void TakeOff(ClothingSlotId slot)
        {
            ItemTypeId worn = Outfit.Worn[slot];
            Outfit.Worn.Remove(slot);
            Inventory.Add(worn, 1);
        }

        /// <summary>
        /// Returns the earliest time the player may claim the merchant's handout, as far as the wait between handouts goes: the wait
        /// (<see cref="GlobalConfig.MerchantHandoutCooldown"/>) counts from the last claim (<see cref="HandoutClaimedAt"/>).
        /// </summary>
        public MetaTime HandoutAvailableAt(SharedGameConfig config) => HandoutClaimedAt + config.Global.MerchantHandoutCooldown;

        /// <summary>
        /// Returns the earliest time the player may dig for treasure again: the cooldown between digs counts from the last dig
        /// (<see cref="LastDigAt"/>).
        /// </summary>
        public MetaTime DigAvailableAt(SharedGameConfig config) => LastDigAt + config.Global.TreasureDigCooldown;

        /// <summary>Describes the items, what is worn and how many allotments, for logs and the operator's release.</summary>
        public override string ToString()
        {
            List<string> parts = new List<string> { new ItemBundle(Inventory.Items).ToString() };
            if (Outfit.Worn.Count > 0)
                parts.Add($"wearing {string.Join(", ", Outfit.Worn.Values)}");
            if (Allotments.Count > 0)
                parts.Add($"{Allotments.Count} allotments");
            return string.Join("; ", parts);
        }
    }
}

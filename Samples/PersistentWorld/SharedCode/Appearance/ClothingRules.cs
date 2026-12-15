using Metaplay.Core.Config;
using Metaplay.Core.Model;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// The rules for clothing: the config build's checks of the slots and the clothing in the config, and the config's part of putting
    /// a garment on and taking it off.
    /// </summary>
    public static class ClothingRules
    {
        /// <summary>
        /// The most characters that an art pack id can have: a clothing slot's id, an item type's art (<see cref="ItemInfo.ClothingArt"/>,
        /// <see cref="ItemInfo.IconArt"/>), and a prop's art.
        /// This guards against a file path pasted in by mistake.
        /// </summary>
        public const int MaxArtLength = 64;

        /// <summary>
        /// Checks the clothing slots: there is at least one, and each has an id that the art pack can name a layer by, a name and a text
        /// for when it is empty.
        /// The config build can't see the art pack, so a unit test checks that the pack has a layer for each slot
        /// (<c>GameConfigBuildTests.EveryGarmentsArt_IsInTheArtPack_InItsSlot</c>).
        /// </summary>
        public static void ValidateSlots(SharedGameConfig config, GameConfigValidationResult validationResult)
        {
            if (config.ClothingSlots.Count == 0)
                validationResult.Error("ClothingSlots", "", "There are no clothing slots, so nothing could be worn.");

            foreach ((ClothingSlotId id, ClothingSlotInfo slot) in config.ClothingSlots)
            {
                if (id.Value.Length > MaxArtLength || !IsArtId(id.Value))
                    validationResult.Error("ClothingSlots", id.ToString(), $"The slot id '{id}' isn't an art pack id: lower-case letters, digits and dashes. It is the name of the slot's layer in the art pack.", columnHint: nameof(ClothingSlotInfo.Id));
                if (string.IsNullOrWhiteSpace(slot.DisplayName))
                    validationResult.Error("ClothingSlots", id.ToString(), $"The slot '{id}' has no DisplayName.", columnHint: nameof(ClothingSlotInfo.DisplayName));
                if (string.IsNullOrWhiteSpace(slot.EmptyText))
                    validationResult.Error("ClothingSlots", id.ToString(), $"The slot '{id}' has no EmptyText, so the wardrobe would show nothing for it when it is empty.", columnHint: nameof(ClothingSlotInfo.EmptyText));
            }
        }

        /// <summary>
        /// Checks the clothing art of the item types: an item type with a clothing slot needs its art, and an item type without a slot
        /// has none, because it is never worn.
        /// The build itself checks that a clothing slot is one in the <c>ClothingSlots</c> sheet.
        /// The config build can't see the art pack, so a unit test checks that the pack has each garment's art
        /// (<c>GameConfigBuildTests.EveryGarmentsArt_IsInTheArtPack_InItsSlot</c>).
        /// </summary>
        public static void ValidateItems(SharedGameConfig config, GameConfigValidationResult validationResult)
        {
            foreach ((ItemTypeId id, ItemInfo item) in config.Items)
            {
                if (item.ClothingSlot != null && string.IsNullOrWhiteSpace(item.ClothingArt))
                    validationResult.Error("Items", id.ToString(), $"Item type '{id}' has a ClothingSlot but no ClothingArt, so a character wearing it would be drawn without it.", columnHint: nameof(ItemInfo.ClothingArt));
                else if (item.ClothingSlot == null && !string.IsNullOrEmpty(item.ClothingArt))
                    validationResult.Error("Items", id.ToString(), $"Item type '{id}' has the ClothingArt '{item.ClothingArt}' but no ClothingSlot, so it is never worn.", columnHint: nameof(ItemInfo.ClothingArt));
                else if (!string.IsNullOrEmpty(item.ClothingArt) && (item.ClothingArt.Length > MaxArtLength || !IsArtId(item.ClothingArt)))
                    validationResult.Error("Items", id.ToString(), $"The ClothingArt '{item.ClothingArt}' of item type '{id}' isn't an art pack id: lower-case letters, digits and dashes.", columnHint: nameof(ItemInfo.ClothingArt));
            }
        }

        /// <summary>
        /// Checks the starter kit's worn rows: a row marked to be worn must be an item type with a clothing slot, and at most one row per
        /// slot can be worn, so that a new player's outfit is never ambiguous.
        /// </summary>
        public static void ValidateStarterKit(SharedGameConfig config, GameConfigValidationResult validationResult)
        {
            Dictionary<ClothingSlotId, ItemTypeId> wornIn = new Dictionary<ClothingSlotId, ItemTypeId>();
            foreach ((ItemTypeId id, StarterKitItem kitItem) in config.StarterKit)
            {
                if (!kitItem.Wear)
                    continue;
                ItemInfo item = kitItem.Item.GetItem(config);
                if (item.ClothingSlot == null)
                {
                    validationResult.Error("StarterKit", id.ToString(), $"The starter kit wears '{id}', which has no ClothingSlot.", columnHint: nameof(StarterKitItem.Wear));
                    continue;
                }
                ClothingSlotId slot = item.ClothingSlot.GetItem(config).Id;
                if (wornIn.TryGetValue(slot, out ItemTypeId other))
                    validationResult.Error("StarterKit", id.ToString(), $"The starter kit wears both '{other}' and '{id}' in the '{slot}' slot; at most one row per slot can be worn.", columnHint: nameof(StarterKitItem.Wear));
                else
                    wornIn[slot] = id;
            }
        }

        /// <summary>
        /// Returns whether <paramref name="art"/> is written as an art pack id: lower-case letters, digits and dashes, not starting or
        /// ending with a dash.
        /// </summary>
        public static bool IsArtId(string art)
        {
            foreach (char c in art)
            {
                if (!((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-'))
                    return false;
            }
            return art.Length > 0 && art[0] != '-' && art[art.Length - 1] != '-';
        }

        #region Changing clothes

        // A player changes clothes in two places, with the same rules:
        // - In a world, the world's actions change the belongings that the world has in custody (WorldWearItem, WorldTakeOffItem).
        // - At home, the player's actions change the belongings in the player's model (PlayerWearItem, PlayerTakeOffItem).
        // Each change has two parts. The first depends only on the action and the config, so every copy of a world can check it
        // (CheckGarment, CheckSlot).
        // The second depends on the belongings, which only the server and the owner's client can see in a world (Belongings.WhyNotWear,
        // Belongings.WhyNotTakeOff).

        /// <summary>
        /// Checks that <paramref name="config"/> lets <paramref name="item"/> be worn in <paramref name="slot"/>: the config has the item
        /// type, with a clothing slot, and <paramref name="slot"/> is that slot.
        /// This is the first part of wearing a garment; the second is <see cref="Belongings.WhyNotWear"/>.
        /// </summary>
        public static MetaActionResult CheckGarment(SharedGameConfig config, ClothingSlotId slot, ItemTypeId item)
        {
            if (item == null || !config.Items.TryGetValue(item, out ItemInfo info))
                return ActionResults.UnknownItemType;
            if (info.ClothingSlot == null)
                return AppearanceResults.NotClothing;
            if (info.ClothingSlot.GetItem(config).Id != slot)
                return AppearanceResults.WrongSlot;
            return MetaActionResult.Success;
        }

        /// <summary>
        /// Checks that <paramref name="slot"/> is one of the clothing slots in <paramref name="config"/>.
        /// This is the first part of taking off a garment; the second is <see cref="Belongings.WhyNotTakeOff"/>.
        /// </summary>
        public static MetaActionResult CheckSlot(SharedGameConfig config, ClothingSlotId slot)
            => slot != null && config.ClothingSlots.ContainsKey(slot) ? MetaActionResult.Success : AppearanceResults.InvalidSlot;

        #endregion
    }
}

using Metaplay.Core;
using Metaplay.Core.Model;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// What a character wears: at most one garment per slot, as an item type.
    /// An empty slot shows the base character's own art, such as its gown and shoes, which aren't items.
    /// <para>
    /// The player's own outfit is <see cref="Belongings.Outfit"/>.
    /// A garment that is worn is out of the inventory until it is taken off.
    /// The player changes clothes at home with <see cref="PlayerWearItem"/> and <see cref="PlayerTakeOffItem"/>, and in a world with
    /// <see cref="WorldWearItem"/> and <see cref="WorldTakeOffItem"/>, on the belongings that the world has in custody.
    /// </para>
    /// <para>
    /// A world shows a copy of the outfit on the player's character (<see cref="WorldCharacter.Outfit"/>):
    /// <list type="bullet">
    /// <item>The character arrives wearing the outfit in the player's belongings in custody (<see cref="WorldPlayerArrived"/>).</item>
    /// <item>After that, only the player's own <see cref="WorldWearItem"/> and <see cref="WorldTakeOffItem"/> change it, and the world
    /// checks those against the outfit in custody.</item>
    /// </list>
    /// </para>
    /// </summary>
    [MetaSerializable]
    public class Outfit
    {
        /// <summary>The garment in each slot that has one.</summary>
        [MetaMember(1)] public MetaDictionary<ClothingSlotId, ItemTypeId> Worn { get; private set; } = new MetaDictionary<ClothingSlotId, ItemTypeId>();

        public Outfit() { }

        /// <summary>Returns whether the two outfits have the same garments in the same slots. A null outfit counts as empty.</summary>
        public static bool SameGarments(Outfit a, Outfit b)
        {
            int numA = a?.Worn.Count ?? 0;
            int numB = b?.Worn.Count ?? 0;
            if (numA != numB)
                return false;
            if (numA == 0)
                return true;
            foreach ((ClothingSlotId slot, ItemTypeId item) in a.Worn)
            {
                if (b.Worn.GetValueOrDefault(slot) != item)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Returns the art that a character wearing this outfit is drawn with, as <paramref name="config"/> has it: each slot where a
        /// garment is worn, with the garment's art.
        /// The slots come in the config's order, from head to feet.
        /// A slot is left out where nothing is worn, or where what is worn has no clothing slot or no clothing art in this config.
        /// </summary>
        public List<(ClothingSlotId Slot, string Art)> GetArt(SharedGameConfig config)
        {
            List<(ClothingSlotId Slot, string Art)> art = new List<(ClothingSlotId Slot, string Art)>();
            if (config == null)
                return art;
            foreach (ClothingSlotId slot in config.ClothingSlots.Keys)
            {
                ItemTypeId worn = Worn.GetValueOrDefault(slot);
                if (worn == null)
                    continue;
                ItemInfo item = config.Items.GetValueOrDefault(worn);
                if (item != null && item.ClothingSlot != null && !string.IsNullOrEmpty(item.ClothingArt))
                    art.Add((slot, item.ClothingArt));
            }
            return art;
        }

        public override string ToString()
        {
            if (Worn.Count == 0)
                return "(nothing)";
            List<string> parts = new List<string>();
            foreach ((ClothingSlotId slot, ItemTypeId item) in Worn)
                parts.Add($"{slot}={item}");
            return string.Join(", ", parts);
        }
    }
}

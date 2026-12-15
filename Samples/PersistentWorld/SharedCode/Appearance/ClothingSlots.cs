using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Model;

namespace Game.Logic
{
    /// <summary>
    /// The id of a clothing slot, as written in the <c>ClothingSlots</c> sheet, such as <c>head</c>.
    /// It is also the slot's name in the art pack: the layer that the slot's garments are drawn in (the manifest's <c>layerOrder</c>),
    /// and the <c>slot</c> of each garment's art.
    /// The id is permanent, because outfits store it.
    /// </summary>
    [MetaSerializable]
    public class ClothingSlotId : StringId<ClothingSlotId> { }

    /// <summary>
    /// A clothing slot, where on the character a garment is worn: a row of the <c>ClothingSlots</c> sheet.
    /// Each garment names its slot (<see cref="ItemInfo.ClothingSlot"/>), and a character wears at most one garment per slot (<see cref="Outfit"/>).
    /// The sheet lists the slots from head to feet, and the wardrobe shows them in that order.
    /// </summary>
    [MetaSerializable]
    public class ClothingSlotInfo : IGameConfigData<ClothingSlotId>
    {
        [MetaMember(1)] public ClothingSlotId Id          { get; private set; }

        /// <summary>The slot's name, as players see it in the wardrobe ("Head").</summary>
        [MetaMember(2)] public string         DisplayName { get; private set; }

        /// <summary>
        /// What the wardrobe says is in the slot when no garment is worn there.
        /// That is the base character's own art in that place, such as "Plain shoes", or "Nothing" where the base character has none.
        /// </summary>
        [MetaMember(3)] public string         EmptyText   { get; private set; }

        public ClothingSlotId ConfigKey => Id;

        ClothingSlotInfo() { }

        public ClothingSlotInfo(ClothingSlotId id, string displayName, string emptyText)
        {
            Id          = id;
            DisplayName = displayName;
            EmptyText   = emptyText;
        }
    }
}

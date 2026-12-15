using Game.Logic;

namespace WebClient.Components.Wardrobe;

/// <summary>One clothing slot as the wardrobe shows it (<see cref="WardrobeContents"/>).</summary>
/// <param name="Slot">The slot, with its name and what it shows when empty.</param>
/// <param name="Garment">The garment worn in the slot, or null when nothing is worn there.</param>
public sealed record WardrobeSlot(ClothingSlotInfo Slot, ItemInfo? Garment);

/// <summary>A garment in the player's inventory, which the wardrobe offers to wear (<see cref="WardrobeContents"/>).</summary>
/// <param name="Garment">The garment's item type.</param>
/// <param name="Slot">The slot that the garment is worn in.</param>
/// <param name="Count">How many of it the inventory has.</param>
public sealed record WardrobeGarment(ItemInfo Garment, ClothingSlotInfo Slot, int Count);

/// <summary>
/// What a wardrobe (<see cref="WardrobePanel"/>) shows of the player's belongings:
/// <list type="bullet">
/// <item>every clothing slot in the config, from head to feet, with the garment worn in it, if any;</item>
/// <item>the clothes in the inventory, from head to feet, and in the config's order within a slot;</item>
/// <item>the art of the garments worn, for the picture of the character.</item>
/// </list>
/// The slots, names, icons and art come from the config that the wardrobe is given: the world's in a world, and the player's own at
/// home.
/// <para>
/// <see cref="Update"/> compares what is shown with the belongings on every refresh, and builds it again only when they differ, so an
/// unchanged outfit and inventory cost no allocations and no render.
/// </para>
/// </summary>
public sealed class WardrobeContents
{
    /// <summary>The slots to show, from head to feet. This is a new list whenever what it shows has changed.</summary>
    public IReadOnlyList<WardrobeSlot> Slots { get; private set; } = Array.Empty<WardrobeSlot>();

    /// <summary>The clothes in the inventory, in the order that they are offered. This is a new list whenever it has changed.</summary>
    public IReadOnlyList<WardrobeGarment> Garments { get; private set; } = Array.Empty<WardrobeGarment>();

    /// <summary>
    /// The art of the garments worn, for the picture of the character, as an outfit key (<see cref="OutfitKeys"/>).
    /// It is empty when nothing is worn, so the base character's own gown and shoes show.
    /// This is built again whenever <see cref="Slots"/> is.
    /// </summary>
    public string Art { get; private set; } = "";

    /// <summary>
    /// The config's clothing, in the order that it is offered in, each with its slot, for the config in <see cref="_orderFrom"/>.
    /// </summary>
    (ItemInfo Garment, ClothingSlotInfo Slot)[] _clothing = Array.Empty<(ItemInfo, ClothingSlotInfo)>();
    SharedGameConfig? _orderFrom;

    /// <summary>
    /// Brings <see cref="Slots"/>, <see cref="Garments"/> and <see cref="Art"/> up to date with <paramref name="belongings"/>, with
    /// the slots, names, icons and art that <paramref name="config"/> has.
    /// Returns whether any of them changed.
    /// </summary>
    public bool Update(Belongings belongings, SharedGameConfig config)
    {
        // Another config can have other slots, and name, draw and order the garments differently, so everything is built again for it.
        bool newConfig = !ReferenceEquals(config, _orderFrom);
        if (newConfig)
        {
            _orderFrom = config;
            List<ClothingSlotInfo> slotOrder = config.ClothingSlots.Values.ToList();
            // OrderBy is stable, so the garments of a slot keep the config's order.
            _clothing = config.Items.Values
                .Where(item => item.ClothingSlot != null)
                .Select(item => (Garment: item, Slot: item.ClothingSlot.GetItem(config)))
                .OrderBy(garment => slotOrder.IndexOf(garment.Slot))
                .ToArray();
        }

        bool slotsChanged    = newConfig || !AreSlotsShown(belongings.Outfit, config);
        bool garmentsChanged = newConfig || !AreGarmentsShown(belongings.Inventory);
        if (slotsChanged)
        {
            List<WardrobeSlot> slots = new List<WardrobeSlot>(config.ClothingSlots.Count);
            foreach (ClothingSlotInfo slot in config.ClothingSlots.Values)
            {
                ItemTypeId? worn = belongings.Outfit.Worn.GetValueOrDefault(slot.Id);
                slots.Add(new WardrobeSlot(slot, worn != null ? config.Items.GetValueOrDefault(worn) : null));
            }
            Slots = slots;
            Art   = OutfitKeys.Of(belongings.Outfit, config);
        }
        if (garmentsChanged)
        {
            List<WardrobeGarment> garments = new List<WardrobeGarment>();
            foreach ((ItemInfo item, ClothingSlotInfo slot) in _clothing)
            {
                int count = belongings.Inventory.Items.GetValueOrDefault(item.Id);
                if (count > 0)
                    garments.Add(new WardrobeGarment(item, slot, count));
            }
            Garments = garments;
        }
        return slotsChanged || garmentsChanged;
    }

    /// <summary>Returns whether <see cref="Slots"/> already shows <paramref name="outfit"/>: the same garment in every slot.</summary>
    bool AreSlotsShown(Outfit outfit, SharedGameConfig config)
    {
        foreach (WardrobeSlot shown in Slots)
        {
            ItemTypeId? worn = outfit.Worn.GetValueOrDefault(shown.Slot.Id);
            if (!ReferenceEquals(shown.Garment, worn != null ? config.Items.GetValueOrDefault(worn) : null))
                return false;
        }
        return true;
    }

    /// <summary>Returns whether <see cref="Garments"/> already shows the clothes in <paramref name="inventory"/>, with the same counts.</summary>
    bool AreGarmentsShown(Inventory inventory)
    {
        int shown = 0;
        foreach ((ItemInfo item, ClothingSlotInfo _) in _clothing)
        {
            int count = inventory.Items.GetValueOrDefault(item.Id);
            if (count == 0)
                continue;
            if (shown >= Garments.Count || Garments[shown].Garment != item || Garments[shown].Count != count)
                return false;
            shown++;
        }
        return shown == Garments.Count;
    }
}

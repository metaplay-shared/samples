using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Serialization;
using WebClient.Components.Wardrobe;

namespace WebClient.Tests
{
    /// <summary>
    /// Tests what the wardrobe shows of the player's belongings (<see cref="WardrobeContents"/>), at home and in a world alike: every
    /// slot from head to feet, the clothes held in their order, and that these are built again only when the belongings change.
    /// The wardrobe itself is tested end to end in <see cref="WardrobeTests"/> and <see cref="HomeWardrobeTests"/>.
    /// </summary>
    [TestFixture]
    public class WardrobeContentsTests
    {
        static readonly SharedGameConfig Config = E2EConfig.Config;

        static ClothingSlotId Head => ClothingSlotId.FromString(E2EConfig.HeadSlot);
        static ClothingSlotId Top  => ClothingSlotId.FromString(E2EConfig.TopSlot);
        static ClothingSlotId Feet => ClothingSlotId.FromString(E2EConfig.Slot("feet"));

        static ItemInfo GarmentFor(ClothingSlotId slot, int n = 0) =>
            Config.Items.Values.Where(info => info.ClothingSlot?.GetItem(Config).Id == slot).Skip(n).FirstOrDefault()
            ?? throw new InvalidOperationException($"The config has no garment {n + 1} for the '{slot}' slot.");

        static Belongings BelongingsOf(IEnumerable<(ClothingSlotId Slot, ItemInfo Garment)> worn, params (ItemInfo Item, int Count)[] held)
        {
            Belongings belongings = new Belongings();
            foreach ((ClothingSlotId slot, ItemInfo garment) in worn)
                belongings.Outfit.Worn[slot] = garment.Id;
            foreach ((ItemInfo item, int count) in held)
                belongings.Inventory.Add(item.Id, count);
            return belongings;
        }

        /// <summary>
        /// Every slot in the config is listed in the config's order, from head to feet, whatever order the garments were put on in, with
        /// nothing where nothing is worn.
        /// The picture's art is each garment's art from the config, in its slot.
        /// </summary>
        [Test]
        public void EverySlot_IsListedFromHeadToFeet_WithTheGarmentsFromTheConfig()
        {
            ItemInfo hat   = GarmentFor(Head);
            ItemInfo shoes = GarmentFor(Feet);

            WardrobeContents contents = new WardrobeContents();
            Assert.That(contents.Update(BelongingsOf(new[] { (Feet, shoes), (Head, hat) }), Config), Is.True);

            Assert.That(contents.Slots, Is.EqualTo(Config.ClothingSlots.Values.Select(slot =>
                new WardrobeSlot(slot, slot.Id == Head ? hat : slot.Id == Feet ? shoes : null))));
            Assert.That(contents.Art, Is.EqualTo($"{Head}={hat.ClothingArt}|{Feet}={shoes.ClothingArt}"));
            Assert.That(contents.Garments, Is.Empty);
        }

        /// <summary>
        /// The clothes held are offered from head to feet, and in the config's order within a slot, with their counts.
        /// What isn't clothing isn't offered.
        /// </summary>
        [Test]
        public void TheClothesHeld_AreOfferedFromHeadToFeet_InTheConfigsOrderWithinASlot()
        {
            ItemInfo firstHat  = GarmentFor(Head, 0);
            ItemInfo secondHat = GarmentFor(Head, 1);
            ItemInfo top       = GarmentFor(Top);
            ItemInfo boots     = GarmentFor(Feet);
            ItemInfo seed      = Config.Items.Values.First(info => Config.Crops.ContainsKey(info.Id));

            WardrobeContents contents = new WardrobeContents();
            contents.Update(BelongingsOf(Array.Empty<(ClothingSlotId, ItemInfo)>(), (boots, 1), (seed, 5), (secondHat, 2), (top, 1), (firstHat, 1)), Config);

            Assert.That(contents.Garments, Is.EqualTo(new[]
            {
                new WardrobeGarment(firstHat, Config.ClothingSlots[Head], 1),
                new WardrobeGarment(secondHat, Config.ClothingSlots[Head], 2),
                new WardrobeGarment(top, Config.ClothingSlots[Top], 1),
                new WardrobeGarment(boots, Config.ClothingSlots[Feet], 1),
            }));
        }

        /// <summary>
        /// Unchanged belongings keep what is shown as it is, so that the wardrobe has nothing to render and the picture isn't drawn
        /// again.
        /// A garment put on, taken off or swapped builds the slots and the art again, and a change in the clothes held builds the
        /// clothes offered again; a change in other items builds nothing.
        /// </summary>
        [Test]
        public void WhatIsShown_IsBuiltAgain_OnlyWhenTheOutfitOrTheClothesHeldChange()
        {
            ItemInfo hat      = GarmentFor(Head, 0);
            ItemInfo otherHat = GarmentFor(Head, 1);
            ItemInfo seed     = Config.Items.Values.First(info => Config.Crops.ContainsKey(info.Id));
            Belongings belongings = BelongingsOf(new[] { (Head, hat) }, (otherHat, 1), (seed, 3));
            WardrobeContents contents = new WardrobeContents();
            contents.Update(belongings, Config);
            IReadOnlyList<WardrobeSlot>    slots    = contents.Slots;
            IReadOnlyList<WardrobeGarment> garments = contents.Garments;
            string                         art      = contents.Art;

            Assert.That(contents.Update(belongings, Config), Is.False);
            Assert.That(contents.Update(MetaSerialization.CloneTagged(belongings, MetaSerializationFlags.IncludeAll, MetaplayCore.Options.ClientLogicVersion, Config), Config), Is.False, "the same belongings in another copy");
            belongings.Inventory.Add(seed.Id, 1);
            Assert.That(contents.Update(belongings, Config), Is.False, "only a seed came");
            Assert.That(contents.Slots, Is.SameAs(slots));
            Assert.That(contents.Garments, Is.SameAs(garments));
            Assert.That(contents.Art, Is.SameAs(art));

            belongings.Inventory.Add(otherHat.Id, 1);
            Assert.That(contents.Update(belongings, Config), Is.True, "a garment held came");
            Assert.That(contents.Garments, Is.EqualTo(new[] { new WardrobeGarment(otherHat, Config.ClothingSlots[Head], 2) }));
            Assert.That(contents.Slots, Is.SameAs(slots), "the outfit didn't change");

            belongings.Wear(Head, otherHat.Id);
            Assert.That(contents.Update(belongings, Config), Is.True, "a garment was swapped");
            Assert.That(contents.Slots.Single(shown => shown.Slot.Id == Head).Garment, Is.SameAs(otherHat));
            Assert.That(contents.Art, Is.Not.EqualTo(art));
            Assert.That(contents.Garments, Is.EqualTo(new[] { new WardrobeGarment(hat, Config.ClothingSlots[Head], 1), new WardrobeGarment(otherHat, Config.ClothingSlots[Head], 1) }));

            belongings.TakeOff(Head);
            Assert.That(contents.Update(belongings, Config), Is.True, "a garment was taken off");
            Assert.That(contents.Slots.Single(shown => shown.Slot.Id == Head).Garment, Is.Null);
            Assert.That(contents.Update(belongings, Config), Is.False);
        }
    }
}

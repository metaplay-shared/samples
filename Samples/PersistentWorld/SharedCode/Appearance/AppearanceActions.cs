using Metaplay.Core;
using Metaplay.Core.Model;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>Why wearing or taking off a garment was refused.</summary>
    public static class AppearanceResults
    {
        /// <summary>The item type isn't clothing, or has no slot.</summary>
        public static readonly MetaActionResult NotClothing    = new MetaActionResult(nameof(NotClothing));

        /// <summary>The slot given isn't the one that the garment is worn in.</summary>
        public static readonly MetaActionResult WrongSlot      = new MetaActionResult(nameof(WrongSlot));

        /// <summary>The slot given isn't one of the config's clothing slots.</summary>
        public static readonly MetaActionResult InvalidSlot    = new MetaActionResult(nameof(InvalidSlot));

        /// <summary>That garment is already worn in its slot.</summary>
        public static readonly MetaActionResult AlreadyWearing = new MetaActionResult(nameof(AlreadyWearing));

        /// <summary>Nothing is worn in the slot, so there is nothing to take off.</summary>
        public static readonly MetaActionResult NothingWorn    = new MetaActionResult(nameof(NothingWorn));
    }

    /// <summary>
    /// The sender puts on a garment (<see cref="Item"/>) from their inventory, in the garment's own slot (<see cref="Slot"/>).
    /// While the sender is in the world, the world has their inventory and outfit in custody, as part of their belongings
    /// (<see cref="CustodyRules"/>).
    /// The garment moves from the inventory in custody into the outfit in custody, and whatever was worn in that slot goes back into the
    /// inventory in the same step; so wearing a garment in an occupied slot swaps the two.
    /// <para>
    /// The sender's character in the world wears the garment at once, as every client sees.
    /// Only the server and the sender's own client can see the belongings in custody, but the change to the visible outfit follows from the
    /// action alone, so every copy of the world makes the same change.
    /// </para>
    /// <para>
    /// For example, the item must be clothing worn in the given slot, and where this copy can see the belongings in custody, the
    /// garment must be in the inventory.
    /// These rules are in <see cref="ClothingRules.CheckGarment"/> and <see cref="Belongings.WhyNotWear"/>, and a change of clothes at
    /// home follows them too (<see cref="PlayerWearItem"/>).
    /// The client sends the slot and the garment, and the server fills in the sender.
    /// </para>
    /// </summary>
    [ModelAction(ActionCodes.WorldWearItem)]
    public class WorldWearItem : WorldClientAction, IBelongingsInCustodyAction
    {
        public ClothingSlotId Slot { get; private set; }
        public ItemTypeId     Item { get; private set; }

        IEnumerable<EntityId> IBelongingsInCustodyAction.GetOwnersOfBelongingsInCustody() { yield return PlayerId; }

        WorldWearItem() { }

        public WorldWearItem(ClothingSlotId slot, ItemTypeId item)
        {
            Slot = slot;
            Item = item;
        }

        /// <summary>Runs the action, and tells the model's client listener the result, whether the action ran or was refused.</summary>
        protected override MetaActionResult Execute(WorldModel model, WorldCharacter character, bool commit)
        {
            MetaActionResult result = Wear(model, character, commit);
            if (commit)
                model.ClientListener.OnClothesChanged(PlayerId, Slot, result);
            return result;
        }

        MetaActionResult Wear(WorldModel model, WorldCharacter character, bool commit)
        {
            MetaActionResult garment = ClothingRules.CheckGarment(model.SharedConfig, Slot, Item);
            if (!garment.IsSuccess)
                return garment;
            // The custody is null only on another player's client, which can't see the wearer's belongings.
            // That client runs only changes of clothes that the server has allowed, so it skips the checks against the belongings, and
            // changes only the visible part: what the character wears.
            BelongingsInCustody custody = model.Custody.ByPlayer.GetValueOrDefault(PlayerId);
            if (custody != null)
            {
                MetaActionResult wear = custody.Belongings.WhyNotWear(Slot, Item);
                if (!wear.IsSuccess)
                    return wear;
            }

            if (commit)
            {
                if (custody != null)
                    custody.Belongings.Wear(Slot, Item);
                character.Outfit.Worn[Slot] = Item;
            }
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// The sender takes off what they wear in <see cref="Slot"/>.
    /// The garment goes back into their inventory in custody (<see cref="CustodyRules"/>), and the character in the world shows the base
    /// character's own art in that slot again, such as its gown or shoes, as every client sees.
    /// <para>
    /// The action is refused if the slot isn't one that garments are worn in, and, where this copy can see the belongings in custody, if
    /// nothing is worn in the slot, or the inventory already has <see cref="Inventory.MaxCount"/> of the garment.
    /// These rules are in <see cref="ClothingRules.CheckSlot"/> and <see cref="Belongings.WhyNotTakeOff"/>, and taking a garment off at
    /// home follows them too (<see cref="PlayerTakeOffItem"/>).
    /// </para>
    /// <para>
    /// The character's visible outfit is a copy of the outfit in custody (<see cref="WorldCharacter.Outfit"/>).
    /// The change to it follows from the action alone, so every copy of the world makes the same change, whether or not it can see
    /// the belongings in custody.
    /// </para>
    /// </summary>
    [ModelAction(ActionCodes.WorldTakeOffItem)]
    public class WorldTakeOffItem : WorldClientAction, IBelongingsInCustodyAction
    {
        public ClothingSlotId Slot { get; private set; }

        IEnumerable<EntityId> IBelongingsInCustodyAction.GetOwnersOfBelongingsInCustody() { yield return PlayerId; }

        WorldTakeOffItem() { }

        public WorldTakeOffItem(ClothingSlotId slot)
        {
            Slot = slot;
        }

        /// <summary>Runs the action, and tells the model's client listener the result, whether the action ran or was refused.</summary>
        protected override MetaActionResult Execute(WorldModel model, WorldCharacter character, bool commit)
        {
            MetaActionResult result = TakeOff(model, character, commit);
            if (commit)
                model.ClientListener.OnClothesChanged(PlayerId, Slot, result);
            return result;
        }

        MetaActionResult TakeOff(WorldModel model, WorldCharacter character, bool commit)
        {
            MetaActionResult slot = ClothingRules.CheckSlot(model.SharedConfig, Slot);
            if (!slot.IsSuccess)
                return slot;
            // The custody is null only on another player's client, which can't see the wearer's belongings.
            // That client runs only changes of clothes that the server has allowed, so it skips the checks against the belongings, and
            // changes only the visible part: what the character wears.
            BelongingsInCustody custody = model.Custody.ByPlayer.GetValueOrDefault(PlayerId);
            if (custody != null)
            {
                MetaActionResult takeOff = custody.Belongings.WhyNotTakeOff(Slot);
                if (!takeOff.IsSuccess)
                    return takeOff;
            }

            if (commit)
            {
                if (custody != null)
                    custody.Belongings.TakeOff(Slot);
                character.Outfit.Worn.Remove(Slot);
            }
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// The player puts on a garment (<see cref="Item"/>) from the inventory at "home" (<see cref="PlayerModel.Belongings"/>), in the
    /// garment's own slot (<see cref="Slot"/>).
    /// The garment moves from the inventory into the outfit, and whatever was worn in that slot goes back into the inventory, so wearing
    /// a garment in an occupied slot swaps the two.
    /// <para>
    /// This is the home's counterpart of <see cref="WorldWearItem"/>, with the same rules (<see cref="ClothingRules.CheckGarment"/>,
    /// <see cref="Belongings.WhyNotWear"/>): for example, the item must be clothing worn in the given slot in the player's config, and the
    /// garment must be in the inventory.
    /// </para>
    /// <para>
    /// The action is refused unless all of the player's belongings are at home (<see cref="PlayerCustody.IsHome"/>), as a join is.
    /// While a world has them in custody, the outfit is the world's to change, and the player's model holds only what reached home
    /// meanwhile.
    /// A check-in takes the belongings from home as they are when it runs (<see cref="PlayerCheckIn"/>).
    /// So a change of clothes made before the check-in goes into the world with the belongings, and one after it is refused until they
    /// are home again.
    /// </para>
    /// </summary>
    [ModelAction(ActionCodes.PlayerWearItem)]
    public class PlayerWearItem : PlayerAction
    {
        public ClothingSlotId Slot { get; private set; }
        public ItemTypeId     Item { get; private set; }

        PlayerWearItem() { }

        public PlayerWearItem(ClothingSlotId slot, ItemTypeId item)
        {
            Slot = slot;
            Item = item;
        }

        public override MetaActionResult Execute(PlayerModel player, bool commit)
        {
            if (!player.Custody.IsHome)
                return ActionResults.BelongingsAway;
            MetaActionResult garment = ClothingRules.CheckGarment(player.GameConfig, Slot, Item);
            if (!garment.IsSuccess)
                return garment;
            MetaActionResult wear = player.Belongings.WhyNotWear(Slot, Item);
            if (!wear.IsSuccess)
                return wear;

            if (commit)
                player.Belongings.Wear(Slot, Item);
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// The player takes off what they wear at "home" in <see cref="Slot"/>, back into the inventory at home
    /// (<see cref="PlayerModel.Belongings"/>).
    /// <para>
    /// This is the home's counterpart of <see cref="WorldTakeOffItem"/>, with the same rules (<see cref="ClothingRules.CheckSlot"/>,
    /// <see cref="Belongings.WhyNotTakeOff"/>): the action is refused if the slot isn't one that garments are worn in, if nothing is
    /// worn there, or if the inventory already has <see cref="Inventory.MaxCount"/> of the garment.
    /// </para>
    /// <para>
    /// Like <see cref="PlayerWearItem"/>, the action is refused unless all of the player's belongings are at home
    /// (<see cref="PlayerCustody.IsHome"/>).
    /// </para>
    /// </summary>
    [ModelAction(ActionCodes.PlayerTakeOffItem)]
    public class PlayerTakeOffItem : PlayerAction
    {
        public ClothingSlotId Slot { get; private set; }

        PlayerTakeOffItem() { }

        public PlayerTakeOffItem(ClothingSlotId slot)
        {
            Slot = slot;
        }

        public override MetaActionResult Execute(PlayerModel player, bool commit)
        {
            if (!player.Custody.IsHome)
                return ActionResults.BelongingsAway;
            MetaActionResult slot = ClothingRules.CheckSlot(player.GameConfig, Slot);
            if (!slot.IsSuccess)
                return slot;
            MetaActionResult takeOff = player.Belongings.WhyNotTakeOff(Slot);
            if (!takeOff.IsSuccess)
                return takeOff;

            if (commit)
                player.Belongings.TakeOff(Slot);
            return MetaActionResult.Success;
        }
    }
}

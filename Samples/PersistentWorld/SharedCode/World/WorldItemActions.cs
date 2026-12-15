using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// Drops a stack of <see cref="Count"/> items of <see cref="Type"/> from the sender's inventory.
    /// </summary>
    [ModelAction(ActionCodes.WorldDropItems)]
    public class WorldDropItems : WorldClientAction, IBelongingsInCustodyAction
    {
        public ItemTypeId Type  { get; private set; }
        public int        Count { get; private set; }

        IEnumerable<EntityId> IBelongingsInCustodyAction.GetOwnersOfBelongingsInCustody() { yield return PlayerId; }

        WorldDropItems() { }

        public WorldDropItems(ItemTypeId type, int count)
        {
            Type  = type;
            Count = count;
        }

        /// <summary>
        /// Runs the drop, and tells the model's client listener what came of it (<see cref="IWorldModelClientListener.OnDropped"/>
        /// or <see cref="IWorldModelClientListener.OnDropRefused"/>).
        /// </summary>
        protected override MetaActionResult Execute(WorldModel model, WorldCharacter character, bool commit)
        {
            MetaActionResult result = Drop(model, character, commit, out GroundItem landed);
            if (commit)
            {
                if (result.IsSuccess)
                    model.ClientListener.OnDropped(PlayerId, landed);
                else
                    model.ClientListener.OnDropRefused(PlayerId, Type, Count, result);
            }
            return result;
        }

        MetaActionResult Drop(WorldModel model, WorldCharacter character, bool commit, out GroundItem landed)
        {
            landed = null;
            if (Type == null || !model.SharedConfig.Items.ContainsKey(Type))
                return ActionResults.UnknownItemType;
            if (Count < 1)
                return ActionResults.InvalidItemCount;
            // The custody is null only on another player's client, which can't see the dropper's belongings.
            // That client runs only drops that the server has allowed, so it skips this check.
            BelongingsInCustody custody = model.Custody.ByPlayer.GetValueOrDefault(PlayerId);
            if (custody != null && !custody.Belongings.Inventory.Has(Type, Count))
                return ActionResults.NotEnoughItems;

            MetaTime   now  = model.CurrentTime;
            IntVector2 tile = PositionRules.DropTileOf(model, character, now);
            if (model.GroundItems.Count + 1 > model.SharedConfig.Global.MaxGroundItemsPerWorld)
                return ActionResults.NoRoomOnGround;

            if (commit)
            {
                // On another player's client, the custody is null, and only the visible part changes: the stack on the ground.
                if (custody != null)
                    custody.Belongings.Inventory.Remove(Type, Count);
                landed = model.AddGroundItem(Type, Count, tile, PlayerId, now);
            }
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// Picks up the ground stack <see cref="GroundItemId"/> into the sender's inventory.
    /// </summary>
    [ModelAction(ActionCodes.WorldPickUpItem)]
    public class WorldPickUpItem : WorldClientAction, IBelongingsInCustodyAction
    {
        /// <summary>The stack to pick up: the one thing that the client sends.</summary>
        public int GroundItemId { get; private set; }

        IEnumerable<EntityId> IBelongingsInCustodyAction.GetOwnersOfBelongingsInCustody() { yield return PlayerId; }

        WorldPickUpItem() { }

        public WorldPickUpItem(int groundItemId)
        {
            GroundItemId = groundItemId;
        }

        /// <summary>
        /// Runs the pick-up, and tells the model's client listener what came of it (<see cref="IWorldModelClientListener.OnPickedUp"/>
        /// or <see cref="IWorldModelClientListener.OnPickUpRefused"/>).
        /// </summary>
        protected override MetaActionResult Execute(WorldModel model, WorldCharacter character, bool commit)
        {
            MetaActionResult result = PickUp(model, character, commit, out GroundItem taken);
            if (commit)
            {
                if (result.IsSuccess)
                    model.ClientListener.OnPickedUp(PlayerId, taken);
                else
                    model.ClientListener.OnPickUpRefused(PlayerId, GroundItemId, result);
            }
            return result;
        }

        MetaActionResult PickUp(WorldModel model, WorldCharacter character, bool commit, out GroundItem taken)
        {
            taken = null;
            MetaTime   now  = model.CurrentTime;
            GroundItem item = model.GroundItems.GetValueOrDefault(GroundItemId);
            if (item == null || GroundItemRules.HasExpired(model, item, now))
                return ActionResults.GroundItemNotFound;
            if (!PositionRules.IsWithinPickUpReach(model, character, item.Tile, now))
                return ActionResults.GroundItemOutOfReach;
            if (!GroundItemRules.IsAllowedToPickUp(model, PlayerId, item))
                return ActionResults.GroundItemNotYours;
            // The custody is null only on another player's client, which can't see the picker's belongings.
            // That client runs only pick-ups that the server has allowed, so it skips this check.
            BelongingsInCustody custody = model.Custody.ByPlayer.GetValueOrDefault(PlayerId);
            if (custody != null && !custody.Belongings.Inventory.CanAdd(item.Type, item.Count))
                return ActionResults.InventoryFull;

            if (commit)
            {
                model.GroundItems.Remove(item.Id);
                // On another player's client, the custody is null, and only the visible part changes: the stack leaves the ground.
                if (custody != null)
                    custody.Belongings.Inventory.Add(item.Type, item.Count);
                taken = item;
            }

            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// Removes the ground stacks that have expired (<see cref="GroundItemRules.HasExpired"/>).
    /// The world's actor issues it now and then.
    /// This is a cleanup: pick-ups already treat an expired stack as gone (<see cref="GroundItemRules.HasExpired"/>),
    /// but a drop's room check counts every stack until this removes it.
    /// </summary>
    [ModelAction(ActionCodes.WorldRemoveExpiredGroundItems)]
    public class WorldRemoveExpiredGroundItems : WorldServerAction
    {
        public override MetaActionResult InvokeExecute(WorldModel model, bool commit)
        {
            if (commit)
            {
                List<int> expired = GroundItemRules.GetExpired(model, model.CurrentTime);
                foreach (int id in expired)
                    model.GroundItems.Remove(id);
            }
            return MetaActionResult.Success;
        }
    }
}

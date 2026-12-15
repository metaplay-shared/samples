using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// A player plants one seed on a tile of their own allotment.
    /// The seed comes from their belongings, which the world has in custody while they are in it
    /// (<see cref="CustodyRules"/>).
    /// <para>
    /// The planting is decided (<see cref="CropRules.WhyNotPlant"/>) and done in this one action, on the world's timeline: the seed
    /// leaves the player's inventory in custody, and the crop is added to the world (<see cref="WorldModel.Crops"/>).
    /// So when two plantings on the same tile are sent, the first to reach the world gets the tile, and the other is refused, with
    /// its seed still in the inventory.
    /// </para>
    /// <para>
    /// The client sends the seed and the tile; the server fills in the sender.
    /// </para>
    /// </summary>
    [ModelAction(ActionCodes.WorldPlantSeed)]
    public class WorldPlantSeed : WorldClientAction, IBelongingsInCustodyAction
    {
        public ItemTypeId Seed { get; private set; }
        public IntVector2 Tile { get; private set; }

        IEnumerable<EntityId> IBelongingsInCustodyAction.GetOwnersOfBelongingsInCustody() { yield return PlayerId; }

        WorldPlantSeed() { }

        public WorldPlantSeed(ItemTypeId seed, IntVector2 tile)
        {
            Seed = seed;
            Tile = tile;
        }

        /// <summary>Runs the planting, and tells the model's client listener how it went: planted, or refused and why.</summary>
        protected override MetaActionResult Execute(WorldModel model, WorldCharacter character, bool commit)
        {
            MetaActionResult result = Plant(model, commit, out Crop planted);
            if (commit)
            {
                if (result.IsSuccess)
                    model.ClientListener.OnPlanted(PlayerId, planted);
                else
                    model.ClientListener.OnPlantRefused(PlayerId, Seed, Tile, result);
            }
            return result;
        }

        MetaActionResult Plant(WorldModel model, bool commit, out Crop planted)
        {
            planted = null;
            MetaActionResult check = CropRules.WhyNotPlant(model, PlayerId, Seed, Tile, out CropInfo info);
            if (!check.IsSuccess)
                return check;

            if (commit)
            {
                // On another player's client, the custody is null, and only the visible part changes: the crop.
                BelongingsInCustody custody = model.Custody.ByPlayer.GetValueOrDefault(PlayerId);
                if (custody != null)
                    custody.Belongings.Inventory.Remove(Seed, 1);
                planted = Crop.Plant(info, model.SharedConfig, Tile, PlayerId, model.CurrentTime);
                model.Crops.Add(Tile, planted);
            }
            return MetaActionResult.Success;
        }
    }

    /// <summary>
    /// A player harvests the ripe crop on a tile, into their belongings in custody (<see cref="CustodyRules"/>).
    /// <para>
    /// For example, the crop must be ripe, and the player must own the allotment that it grows on.
    /// </para>
    /// <para>
    /// In this one action, the crop leaves the tile and the produce joins the player's inventory in custody.
    /// </para>
    /// </summary>
    [ModelAction(ActionCodes.WorldHarvestCrop)]
    public class WorldHarvestCrop : WorldClientAction, IBelongingsInCustodyAction
    {
        /// <summary>The crop's tile. It is the only thing the client sends.</summary>
        public IntVector2 Tile { get; private set; }

        IEnumerable<EntityId> IBelongingsInCustodyAction.GetOwnersOfBelongingsInCustody() { yield return PlayerId; }

        WorldHarvestCrop() { }

        public WorldHarvestCrop(IntVector2 tile)
        {
            Tile = tile;
        }

        /// <summary>Runs the harvest, and tells the model's client listener how it went: harvested, or refused and why.</summary>
        protected override MetaActionResult Execute(WorldModel model, WorldCharacter character, bool commit)
        {
            MetaActionResult result = Harvest(model, character, commit, out Crop harvested);
            if (commit)
            {
                if (result.IsSuccess)
                    model.ClientListener.OnHarvested(PlayerId, harvested);
                else
                    model.ClientListener.OnHarvestRefused(PlayerId, Tile, result);
            }
            return result;
        }

        MetaActionResult Harvest(WorldModel model, WorldCharacter character, bool commit, out Crop crop)
        {
            crop = null;
            MetaTime now = model.CurrentTime;
            crop = model.Crops.GetValueOrDefault(Tile);
            if (crop == null)
                return ActionResults.NoCropThere;
            if (model.TryGetOwnerOfAllotmentAt(Tile) != PlayerId)
                return ActionResults.NotYourAllotment;
            if (!crop.IsRipe(now))
                return ActionResults.CropNotRipe;
            if (!CropRules.IsWithinReach(model, character, Tile, now))
                return ActionResults.CropOutOfReach;
            // The custody is null only on another player's client, which can't see the harvester's belongings.
            // That client runs only harvests that the server has allowed, so it skips this check.
            BelongingsInCustody custody = model.Custody.ByPlayer.GetValueOrDefault(PlayerId);
            if (custody != null && !custody.Belongings.Inventory.CanAdd(crop.Produce, crop.ProduceCount))
                return ActionResults.InventoryFull;

            if (commit)
            {
                model.Crops.Remove(Tile);
                // On another player's client, the custody is null, and only the visible part changes: the crop is gone.
                if (custody != null)
                    custody.Belongings.Inventory.Add(crop.Produce, crop.ProduceCount);
            }
            return MetaActionResult.Success;
        }
    }
}

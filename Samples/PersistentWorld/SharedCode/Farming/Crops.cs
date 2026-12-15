using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using System;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// What one kind of seed grows into: a row of the <c>Crops</c> sheet, keyed by the seed's item type.
    /// It says how long the crop takes to ripen, and what harvesting it gives.
    /// The seed is the key, so each seed has at most one crop.
    /// </summary>
    [MetaSerializable]
    public class CropInfo : IGameConfigData<ItemTypeId>
    {
        /// <summary>
        /// The seed that is planted.
        /// Its id is also the library's key (<see cref="ConfigKey"/>), and having a crop is what makes an item type a seed: a player can
        /// plant any item type that has one.
        /// </summary>
        [MetaMember(1)] public MetaConfigId<ItemInfo> Seed         { get; private set; }

        /// <summary>What a ripe crop is harvested into.</summary>
        [MetaMember(2)] public MetaConfigId<ItemInfo> Produce      { get; private set; }

        /// <summary>How many of <see cref="Produce"/> one harvest gives; at least 1.</summary>
        [MetaMember(3)] public int                    ProduceCount { get; private set; }

        /// <summary>How long a planted seed takes to ripen, in real time; at least a second.</summary>
        [MetaMember(4)] public MetaDuration           GrowTime     { get; private set; }

        /// <summary>
        /// The name of the crop's art in the clearing art pack.
        /// For example, <c>carrot</c> means the sprites <c>crop.carrot-growing</c> and <c>crop.carrot-ripe</c>, and
        /// <c>crop.carrot-sprout</c> if the pack has one.
        /// Null or empty means that the crop has no art, and the client draws it with plain shapes.
        /// </summary>
        [MetaMember(5)] public string                 Art          { get; private set; }

        /// <summary>The id of the seed, <see cref="Seed"/>.</summary>
        public ItemTypeId ConfigKey => (ItemTypeId)Seed.KeyObject;

        CropInfo() { }

        public CropInfo(ItemTypeId seed, ItemTypeId produce, int produceCount, MetaDuration growTime, string art = null)
        {
            Seed         = MetaConfigId<ItemInfo>.FromKey(seed);
            Produce      = MetaConfigId<ItemInfo>.FromKey(produce);
            ProduceCount = produceCount;
            GrowTime     = growTime;
            Art          = art;
        }
    }

    /// <summary>
    /// A crop growing on one tile of an allotment (<see cref="WorldModel.Crops"/>), saved with the world.
    /// <para>
    /// It records when it was planted, when it ripens and what it gives when harvested, all fixed at planting.
    /// So a crop keeps what it was promised, even if the config's grow time or produce changes later.
    /// </para>
    /// <para>
    /// How far the crop has grown is a pure function of its planting time, its ripening time and the moment asked about, in the
    /// world's model time (<see cref="IsRipe"/>, <see cref="StageAt"/>).
    /// So every copy of the world agrees on it, and nothing needs to tick for crops to grow: the result is right however long nobody
    /// has looked.
    /// </para>
    /// </summary>
    [MetaSerializable]
    public sealed class Crop
    {
        [MetaMember(1)] public IntVector2 Tile         { get; private set; }

        /// <summary>The seed that the crop was grown from: the key of its row in <see cref="SharedGameConfig.Crops"/>.</summary>
        [MetaMember(2)] public ItemTypeId Seed         { get; private set; }

        /// <summary>
        /// The player who planted the crop, who owned the allotment then.
        /// They stay the allotment's owner for as long as the crop stands, because selling the allotment clears its crops.
        /// </summary>
        [MetaMember(3)] public EntityId   PlantedBy    { get; private set; }

        /// <summary>When the world accepted the planting, in the world's model time.</summary>
        [MetaMember(4)] public MetaTime   PlantedAt    { get; private set; }

        /// <summary>When the crop is ripe: <see cref="PlantedAt"/> plus the crop's grow time in the config at planting.</summary>
        [MetaMember(5)] public MetaTime   RipeAt       { get; private set; }

        /// <summary>What harvesting the crop gives, as the config had it at planting.</summary>
        [MetaMember(6)] public ItemTypeId Produce      { get; private set; }
        [MetaMember(7)] public int        ProduceCount { get; private set; }

        Crop() { }

        public Crop(IntVector2 tile, ItemTypeId seed, EntityId plantedBy, MetaTime plantedAt, MetaTime ripeAt, ItemTypeId produce, int produceCount)
        {
            Tile         = tile;
            Seed         = seed;
            PlantedBy    = plantedBy;
            PlantedAt    = plantedAt;
            RipeAt       = ripeAt;
            Produce      = produce;
            ProduceCount = produceCount;
        }

        /// <summary>
        /// Creates a crop of <paramref name="info"/>, a crop in <paramref name="config"/>, planted on <paramref name="tile"/> by
        /// <paramref name="plantedBy"/> at <paramref name="now"/>.
        /// </summary>
        public static Crop Plant(CropInfo info, SharedGameConfig config, IntVector2 tile, EntityId plantedBy, MetaTime now)
            => new Crop(tile, info.ConfigKey, plantedBy, now, now + info.GrowTime, info.Produce.GetItem(config).Id, info.ProduceCount);

        /// <summary>
        /// Returns whether the crop is ripe at <paramref name="at"/>, meaning that its grow time has passed since it was planted.
        /// </summary>
        public bool IsRipe(MetaTime at) => at >= RipeAt;

        /// <summary>
        /// Returns how long the crop still has to grow at <paramref name="at"/> before it is ripe, or zero once it is.
        /// </summary>
        public MetaDuration TimeToRipe(MetaTime at) => IsRipe(at) ? MetaDuration.Zero : RipeAt - at;

        /// <summary>
        /// Returns the stage that the crop is in at <paramref name="at"/>.
        /// The growing time is split into <see cref="GlobalConfig.CropGrowingStages"/> equal parts, one for each stage, and once the
        /// crop is ripe, it is in the stage after the last growing stage, whose number is <c>CropGrowingStages</c>.
        /// For example, with 3 stages and a grow time of 90 seconds, the crop is in stage 0 for the first 30 seconds, in stage 1 for
        /// the next 30 and in stage 2 for the last 30, and then it is ripe, in stage 3.
        /// Every crop goes through the same stages. The client draws them with the crop's sprites (<see cref="CropInfo.Art"/>), or with
        /// plain shapes for a crop that has no art.
        /// </summary>
        public int StageAt(SharedGameConfig config, MetaTime at)
        {
            int stages = config.Global.CropGrowingStages;
            if (IsRipe(at))
                return stages;
            long total   = (RipeAt - PlantedAt).Milliseconds;
            long elapsed = (at - PlantedAt).Milliseconds;
            if (total <= 0 || elapsed <= 0)
                return 0;
            return (int)Math.Min(stages - 1, elapsed * stages / total);
        }

        /// <summary>
        /// Returns when the crop next looks different after <paramref name="at"/>: the moment it reaches its next stage
        /// (<see cref="StageAt"/>), the last of which is ripening.
        /// Returns null once the crop is ripe.
        /// A client that draws crops needn't look at them again before the earliest of these times, unless the world changes.
        /// </summary>
        public MetaTime? NextStageAt(SharedGameConfig config, MetaTime at)
        {
            if (IsRipe(at))
                return null;
            int stages = config.Global.CropGrowingStages;
            int stage  = StageAt(config, at);
            if (stage >= stages - 1)
                return RipeAt;
            // StageAt is floor(elapsed * N / total), so stage + 1 starts at the first whole millisecond where elapsed * N >= (stage + 1) * total.
            long total   = (RipeAt - PlantedAt).Milliseconds;
            long elapsed = ((stage + 1) * total + stages - 1) / stages;
            return PlantedAt + MetaDuration.FromMilliseconds(elapsed);
        }
    }

    /// <summary>
    /// The rules of farming: where a player may plant and harvest.
    /// How far a crop has grown is worked out by the crop itself (<see cref="Crop.StageAt"/>).
    /// <para>
    /// Where a character is, and whether a tile is within its reach, come from <see cref="PositionRules"/>.
    /// </para>
    /// </summary>
    public static class CropRules
    {
        /// <summary>
        /// Returns whether the character can reach <paramref name="tile"/> to plant on it or harvest from it.
        /// The tile must be the one the character is on, or one next to it, the same as for picking up.
        /// </summary>
        public static bool IsWithinReach(WorldModel world, WorldCharacter character, IntVector2 tile, MetaTime at)
            => PositionRules.IsWithinPickUpReach(world, character, tile, at);

        /// <summary>
        /// Returns why the player can't plant on <paramref name="tile"/> as far as the tile and its allotment go, or success if they can.
        /// The tile must be on an allotment that the player owns, with no crop on it.
        /// Items lying on the tile don't stop a planting.
        /// This doesn't check reach (<see cref="IsWithinReach"/>).
        /// </summary>
        public static MetaActionResult WhyNotPlantableBy(WorldModel world, EntityId playerId, IntVector2 tile)
        {
            AllotmentId allotment = world.Layout.TryGetAllotmentAt(tile);
            if (allotment == null)
                return ActionResults.NotOnAllotment;
            if (world.TryGetAllotmentOwner(allotment) != playerId)
                return ActionResults.NotYourAllotment;
            if (world.Crops.ContainsKey(tile))
                return ActionResults.TileNotEmpty;
            return MetaActionResult.Success;
        }

        /// <summary>
        /// Returns why the player can't plant one <paramref name="seed"/> on <paramref name="tile"/> now, or success if they can.
        /// <see cref="WorldPlantSeed"/> decides by this.
        /// For example, the tile must be on the player's own allotment with no crop on it (<see cref="WhyNotPlantableBy"/>), the player's
        /// character must be on the tile or next to it, and the seed must be in the player's inventory.
        /// </summary>
        public static MetaActionResult WhyNotPlant(WorldModel world, EntityId playerId, ItemTypeId seed, IntVector2 tile, out CropInfo crop)
        {
            crop = null;
            WorldCharacter character = world.Characters.GetValueOrDefault(playerId);
            if (character == null)
                return ActionResults.PlayerNotInWorld;
            if (seed == null || !world.SharedConfig.Crops.TryGetValue(seed, out crop))
                return ActionResults.UnknownSeed;
            MetaActionResult plantable = WhyNotPlantableBy(world, playerId, tile);
            if (!plantable.IsSuccess)
                return plantable;
            if (!IsWithinReach(world, character, tile, world.CurrentTime))
                return ActionResults.CropOutOfReach;
            // The custody is null only on another player's client, which can't see the planter's belongings.
            // That client runs only plantings that the server has allowed, so it skips this check.
            BelongingsInCustody custody = world.Custody.ByPlayer.GetValueOrDefault(playerId);
            if (custody != null && !custody.Belongings.Inventory.Has(seed, 1))
                return ActionResults.NotEnoughItems;
            return MetaActionResult.Success;
        }

        /// <summary>
        /// Finds the tile that a player standing on <paramref name="from"/> would plant on.
        /// That is the tile they stand on if they may plant there (<see cref="WhyNotPlantableBy"/>), and otherwise the first tile
        /// next to it where they may, in <see cref="PositionRules.Neighbours"/> order.
        /// The tiles in <paramref name="skip"/> count as taken: they are the tiles of the player's own plantings that have been sent
        /// but haven't run yet.
        /// Returns false if there is no such tile within reach.
        /// The client uses this to offer planting; the world decides as the planting runs.
        /// </summary>
        public static bool TryFindPlantTile(WorldModel world, EntityId playerId, IntVector2 from, IReadOnlyCollection<IntVector2> skip, out IntVector2 tile)
        {
            tile = from;
            if (IsPlantable(world, playerId, from, skip))
                return true;
            foreach (IntVector2 offset in PositionRules.Neighbours)
            {
                tile = from + offset;
                if (IsPlantable(world, playerId, tile, skip))
                    return true;
            }
            return false;
        }

        static bool IsPlantable(WorldModel world, EntityId playerId, IntVector2 tile, IReadOnlyCollection<IntVector2> skip)
        {
            if (!WhyNotPlantableBy(world, playerId, tile).IsSuccess)
                return false;
            foreach (IntVector2 skipped in skip)
            {
                if (skipped == tile)
                    return false;
            }
            return true;
        }

        /// <summary>
        /// Returns the nearest crop on the player's own allotments within reach of <paramref name="from"/> that is ripe at
        /// <paramref name="at"/> (if <paramref name="ripe"/> is true) or still growing (if it is false).
        /// That is the crop on <paramref name="from"/> itself, and otherwise the first one next to it, in
        /// <see cref="PositionRules.Neighbours"/> order.
        /// Returns null if there is none.
        /// </summary>
        public static Crop TryFindOwnCropInReach(WorldModel world, EntityId playerId, IntVector2 from, MetaTime at, bool ripe)
        {
            Crop crop = TryGetOwnCropAt(world, playerId, from, at, ripe);
            if (crop != null)
                return crop;
            foreach (IntVector2 offset in PositionRules.Neighbours)
            {
                crop = TryGetOwnCropAt(world, playerId, from + offset, at, ripe);
                if (crop != null)
                    return crop;
            }
            return null;
        }

        static Crop TryGetOwnCropAt(WorldModel world, EntityId playerId, IntVector2 tile, MetaTime at, bool ripe)
        {
            Crop crop = world.Crops.GetValueOrDefault(tile);
            if (crop == null || crop.IsRipe(at) != ripe)
                return null;
            return world.TryGetOwnerOfAllotmentAt(tile) == playerId ? crop : null;
        }

        /// <summary>
        /// Call this when the allotment has just been sold: its crops are lost.
        /// They are removed from the world at once, so whoever buys the allotment next starts with bare soil.
        /// </summary>
        public static void ClearCropsOn(WorldModel world, AllotmentId allotmentId)
        {
            List<IntVector2> lost = new List<IntVector2>();
            foreach ((IntVector2 tile, Crop _) in world.Crops)
            {
                if (world.Layout.TryGetAllotmentAt(tile) == allotmentId)
                    lost.Add(tile);
            }
            foreach (IntVector2 tile in lost)
                world.Crops.Remove(tile);
        }
    }
}

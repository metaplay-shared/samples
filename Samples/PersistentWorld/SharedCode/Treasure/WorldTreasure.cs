using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using System;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// Which part of the world a treasure is in.
    /// Along with <see cref="TreasureHintInfo"/>, this defines the client-visible hint about the treasure's location.
    /// </summary>
    [MetaSerializable]
    public enum TreasureRegion
    {
        NorthWest = 0,
        North     = 1,
        NorthEast = 2,
        West      = 3,
        Center    = 4,
        East      = 5,
        SouthWest = 6,
        South     = 7,
        SouthEast = 8,
    }

    /// <summary>What a dig turned up (<see cref="WorldDig"/>).</summary>
    [MetaSerializable]
    public enum DigResult
    {
        /// <summary>The tile was dug, and nothing was there.</summary>
        Nothing = 0,

        /// <summary>The treasure was buried there, and the digger has it.</summary>
        Found   = 1,
    }

    /// <summary>The public part of a treasure waiting to be found.</summary>
    [MetaSerializable]
    public class BuriedTreasure
    {
        /// <summary>The treasure's id in the world.</summary>
        [MetaMember(1)] public int            Id        { get; private set; }

        /// <summary>The label of its hint (<see cref="SharedGameConfig.TreasureHints"/>): what its tile is near.</summary>
        [MetaMember(2)] public TreasureHintId HintLabel { get; private set; }

        /// <summary>The part of the world its tile is in (<see cref="MapLayoutInfo.TreasureRegionOf"/>).</summary>
        [MetaMember(3)] public TreasureRegion Region    { get; private set; }

        /// <summary>When it was buried, in the world's model time.</summary>
        [MetaMember(4)] public MetaTime       BuriedAt  { get; private set; }

        BuriedTreasure() { }

        public BuriedTreasure(int id, TreasureHintId hintLabel, TreasureRegion region, MetaTime buriedAt)
        {
            Id        = id;
            HintLabel = hintLabel;
            Region    = region;
            BuriedAt  = buriedAt;
        }
    }

    /// <summary>
    /// A world's treasure, as clients see it (<see cref="WorldModel.Treasure"/>): whether one is waiting to be found, and its hint.
    /// The treasure's exact location and its contents are in <see cref="TreasureSecrets"/>, which is not sent to clients.
    /// </summary>
    [MetaSerializable]
    public class WorldTreasure
    {
        /// <summary>The treasure waiting to be found, or null. There is at most one at a time.</summary>
        [MetaMember(1)] public BuriedTreasure Buried { get; set; }

        /// <summary>The number the next treasure gets.</summary>
        [MetaMember(2)] public int            NextId { get; private set; } = 1;

        public BuriedTreasure Bury(TreasureHintId hintLabel, TreasureRegion region, MetaTime at)
        {
            Buried = new BuriedTreasure(NextId++, hintLabel, region, at);
            return Buried;
        }
    }

    /// <summary>
    /// What only the server knows about a world's treasure (<see cref="WorldModel.TreasureSecrets"/>),
    /// such as its exact location and its contents.
    /// <para>
    /// It is <c>[ServerOnly]</c> on the model, so it is saved, but not sent to clients.
    /// The world's actor sets the schedule directly (<see cref="Schedule"/>).
    /// The actions that bury and find a treasure set the rest, only on the server's copy.
    /// Only server-side code reads it, never an action's execution or a tick (<see cref="TreasureRules"/>).
    /// </para>
    /// </summary>
    [MetaSerializable]
    public class TreasureSecrets
    {
        /// <summary>Treasure's location, or null when there is none.</summary>
        [MetaMember(1)] public IntVector2?   Tile             { get; private set; }

        /// <summary>What the treasure contains, or null when there is none.</summary>
        [MetaMember(2)] public ItemBundle    Contents         { get; private set; }

        /// <summary>
        /// When the next treasure is buried, or null while none is scheduled.
        /// The server won't schedule a new treasure while the previous one still exists.
        /// </summary>
        [MetaMember(3)] public MetaTime?     NextBurialAt     { get; private set; }

        /// <summary>
        /// This world's own burial interval, which an operator sets in place of the configured one, or null for none.
        /// </summary>
        [MetaMember(4)] public MetaDuration? IntervalOverride { get; private set; }

        public void OnBuried(IntVector2? tile, ItemBundle contents)
        {
            Tile         = tile;
            Contents     = contents;
            NextBurialAt = null;
        }

        /// <summary>
        /// Call this when the treasure is gone, found or removed.
        /// The next one is left unscheduled, for the world's actor to schedule.
        /// </summary>
        public void OnGone()
        {
            Tile         = null;
            Contents     = null;
            NextBurialAt = null;
        }

        /// <summary>
        /// Sets when the next treasure is buried, and this world's own burial interval (null for none).
        /// Only the world's actor calls this: when it schedules the next treasure, and when an operator sets or clears the interval.
        /// </summary>
        public void Schedule(MetaTime? nextBurialAt, MetaDuration? intervalOverride)
        {
            NextBurialAt     = nextBurialAt;
            IntervalOverride = intervalOverride;
        }
    }

    /// <summary>A treasure that the world's actor has chosen to bury: its tile, hint and region, and what it holds.</summary>
    public sealed record TreasureBurial(IntVector2 Tile, TreasureHintId Label, TreasureRegion Region, ItemBundle Contents);

    /// <summary>
    /// The rules of buried treasure.
    /// <list type="bullet">
    /// <item>The public rules run anywhere: who may dig, which region of the map a tile is in, and which tiles can be dug
    /// (<see cref="CheckDigger"/>, and the layout's <see cref="MapLayoutInfo.TreasureRegionOf"/> and <see cref="MapLayoutInfo.IsDiggable"/>).</item>
    /// <item>The rules that read <see cref="WorldModel.TreasureSecrets"/> or server-only config
    /// (<see cref="SharedGameConfig.TreasureContents"/>, and the burial interval and spread in <see cref="GlobalConfig"/>) are for
    /// the server alone: <see cref="TryChooseBurial"/>, <see cref="IsBurialDue"/>, <see cref="NextBurialDelay"/>,
    /// <see cref="GenerateContents"/> and <see cref="WorldDig.AugmentOnServer"/>.
    /// A client doesn't have the real values, so an action's execution or a tick must never read them.</item>
    /// </list>
    /// </summary>
    public static class TreasureRules
    {
        /// <summary>
        /// Returns why the player can't dig at <paramref name="at"/>, or success if they can.
        /// <paramref name="tile"/> is the tile they would dig.
        /// <see cref="WorldDig"/> asks this at the world's model time, and the web client asks it at the world's drawing time.
        /// <para>
        /// For example, the player needs a shovel (<see cref="GlobalConfig.ShovelItem"/>), and their last dig must be at least
        /// <see cref="GlobalConfig.TreasureDigCooldown"/> ago.
        /// </para>
        /// <para>
        /// Whether the tile can be dug (<see cref="MapLayoutInfo.IsDiggable"/>) is checked last, because it depends on where the
        /// character is.
        /// The world judges where the character is at its own model time, while the client draws the character a little behind or
        /// ahead of that time, so while the character walks, the two can briefly disagree about the tile.
        /// With the tile checked last, a refusal for it means that every other check passed, and the Dig button shows the reasons that
        /// don't change as the player walks, such as a missing shovel, ahead of this one.
        /// </para>
        /// </summary>
        public static MetaActionResult CheckDigger(WorldModel world, EntityId playerId, MetaTime at, out IntVector2 tile)
        {
            tile = IntVector2.Zero;
            WorldCharacter character = world.Characters.GetValueOrDefault(playerId);
            if (character == null)
                return ActionResults.PlayerNotInWorld;
            tile = world.GetPose(character, at).Tile;
            // The custody is null only on another player's client, which can't see the digger's belongings.
            // That client runs only digs that the server has allowed, so it skips these checks.
            BelongingsInCustody custody = world.Custody.ByPlayer.GetValueOrDefault(playerId);
            if (custody != null)
            {
                if (!custody.Belongings.Inventory.Has(world.SharedConfig.ShovelType.Id, 1))
                    return ActionResults.NoShovel;
                if (at < custody.Belongings.DigAvailableAt(world.SharedConfig))
                    return ActionResults.DigTooSoon;
            }
            if (!world.Layout.IsDiggable(tile))
                return ActionResults.CantDigHere;
            return MetaActionResult.Success;
        }

        /// <summary>
        /// Returns how long from now the next treasure is buried.
        /// If an operator has set the world's own interval, it is exactly that.
        /// Otherwise it is the configured interval plus a random part of the configured spread.
        /// For example, with an interval of 50 minutes and a spread of 20, it is anything from 50 to 70 minutes.
        /// This reads server-only config, so only the world's actor may call it.
        /// </summary>
        public static MetaDuration NextBurialDelay(SharedGameConfig config, MetaDuration? intervalOverride, RandomPCG rng)
        {
            if (intervalOverride is MetaDuration own)
                return own;
            GlobalConfig global = config.Global;
            return global.TreasureBurialInterval + MetaDuration.FromMilliseconds(rng.NextLong(global.TreasureBurialSpread.Milliseconds + 1));
        }

        /// <summary>
        /// Returns whether a treasure is due to be buried at <paramref name="now"/>: none is buried already, one is scheduled, and its
        /// time has come.
        /// This reads server-only state, so only the world's actor may call it.
        /// </summary>
        public static bool IsBurialDue(WorldModel model, MetaTime now)
            => model.Treasure.Buried == null && model.TreasureSecrets.NextBurialAt is MetaTime due && now >= due;

        /// <summary>
        /// Returns a treasure's contents: every entry of the contents in <paramref name="config"/>
        /// (<see cref="SharedGameConfig.TreasureContents"/>), each in an amount generated from its smallest to its largest, both included.
        /// This reads the server-only contents config, so only the world's actor may call it.
        /// </summary>
        public static ItemBundle GenerateContents(SharedGameConfig config, RandomPCG rng)
        {
            MetaDictionary<ItemTypeId, int> items = new MetaDictionary<ItemTypeId, int>();
            foreach (TreasureContentEntry entry in config.TreasureContents.Entries)
            {
                if (entry.Item == null || entry.Max < 1)
                    continue;
                ItemTypeId type   = entry.Item.GetItem(config).Id;
                int        min    = Math.Max(1, entry.Min);
                int        max    = Math.Max(min, entry.Max);
                int        amount = rng.NextIntMinMax(min, max + 1);
                items[type] = items.GetValueOrDefault(type) + amount;
            }
            return new ItemBundle(items);
        }

        /// <summary>
        /// Chooses where to bury a treasure and what it contains.
        /// The tile is one of the layout's candidate tiles, chosen at random.
        /// Given <paramref name="near"/>, it is instead the candidate nearest to that tile, and the first in the layout's order
        /// among equally near ones.
        /// Returns null if the layout has no candidate tiles.
        /// This reads the server-only contents config, so only the world's actor may call it.
        /// </summary>
        public static TreasureBurial TryChooseBurial(WorldModel model, RandomPCG rng, IntVector2? near = null)
        {
            MapLayoutInfo               layout = model.Layout;
            IReadOnlyList<TreasureSpot> spots  = layout.TreasureSpots;
            if (spots.Count == 0)
                return null;

            TreasureSpot chosen;
            if (near is IntVector2 target)
            {
                chosen = spots[0];
                long best = long.MaxValue;
                foreach (TreasureSpot spot in spots)
                {
                    long dx = spot.Tile.X - target.X;
                    long dy = spot.Tile.Y - target.Y;
                    long distance = dx * dx + dy * dy;
                    if (distance < best)
                    {
                        best   = distance;
                        chosen = spot;
                    }
                }
            }
            else
                chosen = spots[rng.NextInt(spots.Count)];

            return new TreasureBurial(chosen.Tile, chosen.Label.GetItem(model.SharedConfig).Label, layout.TreasureRegionOf(chosen.Tile), GenerateContents(model.SharedConfig, rng));
        }
    }
}

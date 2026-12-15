using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Math;
using System;
using System.Collections.Generic;

namespace Game.BotClient
{
    /// <summary>How a bot picks a world from the world list (<see cref="BotBehaviourOptions.WorldChoice"/>).</summary>
    public enum BotWorldChoice
    {
        /// <summary>
        /// The world with the most players online, so that bots pile into one world
        /// (<see cref="BotChoices.ChooseWorld(IReadOnlyList{WorldListEntry}, IReadOnlySet{EntityId})"/>).
        /// </summary>
        Fullest,

        /// <summary>
        /// Any world that isn't full, at random, so that bots spread over the worlds (<see cref="BotChoices.TryChooseRandomWorld"/>).
        /// </summary>
        Random,
    }

    /// <summary>What a bot does once it is in a world (<see cref="BotBehaviourOptions.Activity"/>).</summary>
    public enum BotActivity
    {
        /// <summary>
        /// Walk around, and, with <see cref="BotBehaviourOptions.ItemTraffic"/>, drop items and pick up what other bots dropped.
        /// </summary>
        Wander,

        /// <summary>
        /// Stand in one place, and drop a stack and pick that stack up again, over and over (<see cref="DropAndPickUpCycle"/>).
        /// </summary>
        DropAndPickUp,
    }

    /// <summary>
    /// The bot's decisions that depend only on their inputs, kept apart from <see cref="BotClient"/> so that they can be unit-tested.
    /// <c>Backend/SharedCode.Tests</c> compiles this file in for that.
    /// The decisions are:
    /// <list type="bullet">
    /// <item>which world to join from the world list;</item>
    /// <item>where to walk next on a layout;</item>
    /// <item>what to drop;</item>
    /// <item>which ground stack to pick up, or to walk to.</item>
    /// </list>
    /// </summary>
    public static class BotChoices
    {
        /// <summary>
        /// How many random tiles <see cref="TryPickDestination"/> tries before it gives up on an area that is mostly unwalkable.
        /// </summary>
        public const int MaxDestinationTries = 20;

        /// <summary>
        /// How far below the game's limit on ground stacks (<c>MaxGroundItemsPerWorld</c>) a bot stops dropping (<see cref="MayDrop"/>).
        /// This keeps the bots clear of the limit, at which the world refuses drops.
        /// For example, with a limit of 300 stacks, the bots stop dropping once there are 270 on the ground.
        /// </summary>
        public const int GroundStacksHeadroom = 30;

        /// <summary>
        /// Returns the world to join from <paramref name="worlds"/>: the one with the most players online, leaving out the worlds that
        /// are full or in <paramref name="refused"/>.
        /// This makes the bots pile into one world.
        /// A tie goes to the lowest world id, the same way for every bot, so bots that look at the same list choose the same world.
        /// Returns null if no world can be joined.
        /// </summary>
        public static WorldListEntry ChooseWorld(IReadOnlyList<WorldListEntry> worlds, IReadOnlySet<EntityId> refused)
        {
            WorldListEntry best = null;
            foreach (WorldListEntry world in worlds)
            {
                if (world.IsFull || refused.Contains(world.WorldId))
                    continue;
                if (best == null || world.PlayersOnline > best.PlayersOnline || (world.PlayersOnline == best.PlayersOnline && world.WorldId.CompareTo(best.WorldId) < 0))
                    best = world;
            }
            return best;
        }

        /// <summary>
        /// Returns a random world from <paramref name="worlds"/>, leaving out the worlds that are full or in <paramref name="refused"/>.
        /// Each remaining world is equally likely, so the bots spread over the worlds.
        /// Returns null if no world can be joined.
        /// </summary>
        public static WorldListEntry TryChooseRandomWorld(IReadOnlyList<WorldListEntry> worlds, IReadOnlySet<EntityId> refused, RandomPCG rnd)
        {
            List<WorldListEntry> open = new List<WorldListEntry>();
            foreach (WorldListEntry world in worlds)
            {
                if (!world.IsFull && !refused.Contains(world.WorldId))
                    open.Add(world);
            }
            return open.Count == 0 ? null : open[rnd.NextInt(open.Count)];
        }

        /// <summary>
        /// Returns the world to join from <paramref name="worlds"/>, chosen as <paramref name="how"/> says, or null if no world can
        /// be joined.
        /// </summary>
        public static WorldListEntry ChooseWorld(IReadOnlyList<WorldListEntry> worlds, IReadOnlySet<EntityId> refused, BotWorldChoice how, RandomPCG rnd) => how switch
        {
            BotWorldChoice.Random => TryChooseRandomWorld(worlds, refused, rnd),
            _                     => ChooseWorld(worlds, refused),
        };

        /// <summary>
        /// Picks a random walkable tile of <paramref name="grid"/> within <paramref name="radius"/> tiles of <paramref name="from"/> in
        /// each direction, other than <paramref name="from"/> itself.
        /// The tiles are drawn only from the part of that square that is inside the map, so a character at the map's edge isn't offered
        /// tiles outside it.
        /// Only the tile itself is checked, not the route to it: the server finds the route when it takes the move, and refuses the move
        /// if there is no route.
        /// Returns false if no such tile turned up in <see cref="MaxDestinationTries"/> tries.
        /// </summary>
        public static bool TryPickDestination(IRouteGrid grid, IntVector2 from, int radius, RandomPCG rnd, out IntVector2 destination)
        {
            int minX = Math.Max(0, from.X - radius);
            int maxX = Math.Min(grid.Width - 1, from.X + radius);
            int minY = Math.Max(0, from.Y - radius);
            int maxY = Math.Min(grid.Height - 1, from.Y + radius);
            for (int attempt = 0; attempt < MaxDestinationTries && minX <= maxX && minY <= maxY; attempt++)
            {
                IntVector2 candidate = new IntVector2(rnd.NextIntMinMax(minX, maxX + 1), rnd.NextIntMinMax(minY, maxY + 1));
                if (candidate != from && grid.IsWalkable(candidate))
                {
                    destination = candidate;
                    return true;
                }
            }
            destination = default;
            return false;
        }

        /// <summary>
        /// Parses the <c>BotBehaviour:TargetWorldId</c> option.
        /// Returns <see cref="EntityId.None"/> for an empty value, and the world's id for a well-formed one.
        /// Throws for anything else, so that the options refuse to load with a malformed id.
        /// </summary>
        public static EntityId ParseTargetWorld(string targetWorldId)
        {
            if (string.IsNullOrWhiteSpace(targetWorldId))
                return EntityId.None;
            return EntityId.ParseFromStringWithKind(EntityKindGame.World, targetWorldId.Trim());
        }

        /// <summary>
        /// Returns whether a drop that is due may be sent now: it may if the world has fewer than <paramref name="maxGroundStacks"/> minus
        /// <see cref="GroundStacksHeadroom"/> stacks on the ground (<paramref name="groundStacks"/>).
        /// </summary>
        public static bool MayDrop(int groundStacks, int maxGroundStacks) => groundStacks < maxGroundStacks - GroundStacksHeadroom;

        /// <summary>
        /// Chooses what a wandering bot drops from <paramref name="inventory"/>: a random item type that the bot holds more than
        /// <paramref name="minKept"/> of, and a random count from one to what it holds beyond <paramref name="minKept"/>,
        /// but no more than <paramref name="maxCount"/>.
        /// So the bot always keeps <paramref name="minKept"/> of each type.
        /// Worn garments aren't in the inventory, so a bot never drops what it wears.
        /// Returns false if there is nothing to drop.
        /// </summary>
        public static bool TryChooseDrop(Inventory inventory, int minKept, int maxCount, RandomPCG rnd, out ItemTypeId type, out int count)
        {
            List<ItemTypeId> spare = SpareTypes(inventory, minKept);
            if (spare.Count == 0 || maxCount < 1)
            {
                type  = null;
                count = 0;
                return false;
            }

            type  = spare[rnd.NextInt(spare.Count)];
            count = rnd.NextIntMinMax(1, Math.Min(inventory.Items.GetValueOrDefault(type) - minKept, maxCount) + 1);
            return true;
        }

        /// <summary>
        /// Chooses what a bot in <see cref="BotActivity.DropAndPickUp"/> drops from <paramref name="inventory"/>: a random item type that
        /// the bot holds more than <paramref name="minKept"/> of, and <paramref name="count"/> of it, or all it holds beyond
        /// <paramref name="minKept"/> if that is fewer.
        /// Worn garments aren't in the inventory, so they are never dropped.
        /// Returns false if there is nothing to drop.
        /// </summary>
        public static bool TryChooseDropToPickUp(Inventory inventory, int minKept, int count, RandomPCG rnd, out ItemTypeId type, out int dropCount)
        {
            List<ItemTypeId> spare = SpareTypes(inventory, minKept);
            if (spare.Count == 0 || count < 1)
            {
                type      = null;
                dropCount = 0;
                return false;
            }

            type      = spare[rnd.NextInt(spare.Count)];
            dropCount = Math.Min(inventory.Items.GetValueOrDefault(type) - minKept, count);
            return true;
        }

        /// <summary>
        /// Returns the item types that <paramref name="inventory"/> holds more than <paramref name="minKept"/> of, in the inventory's order.
        /// </summary>
        static List<ItemTypeId> SpareTypes(Inventory inventory, int minKept)
        {
            List<ItemTypeId> spare = new List<ItemTypeId>();
            foreach ((ItemTypeId held, int heldCount) in inventory.Items)
            {
                if (heldCount > minKept)
                    spare.Add(held);
            }
            return spare;
        }

        /// <summary>
        /// Returns a stack of the bot's own that it can pick up while standing on <paramref name="tile"/>, or null if there is none.
        /// The stack must have been dropped by <paramref name="playerId"/>, lie on the tile or one of the eight around it (the world's
        /// reach for a pick-up), and not have expired at <paramref name="at"/>.
        /// The game's rule (<see cref="GroundItemRules.IsAllowedToPickUp"/>) lets the player who dropped a stack take it back wherever it lies.
        /// If there are several such stacks, this returns the one with the lowest id.
        /// </summary>
        public static GroundItem OwnStackInReach(WorldModel world, EntityId playerId, IntVector2 tile, MetaTime at)
        {
            GroundItem lowest = null;
            foreach (GroundItem stack in world.GroundItems.Values)
            {
                if (stack.DroppedBy != playerId || !PositionRules.AreTilesAdjacent(tile, stack.Tile)
                    || GroundItemRules.HasExpired(world, stack, at) || !GroundItemRules.IsAllowedToPickUp(world, playerId, stack))
                    continue;
                if (lowest == null || stack.Id < lowest.Id)
                    lowest = stack;
            }
            return lowest;
        }

        /// <summary>
        /// Returns whether a bot would pick up <paramref name="stack"/>: the stack hasn't expired at <paramref name="at"/>, the game's rule
        /// lets <paramref name="playerId"/> take it, and the bot didn't drop it itself, since a bot drops things for others to take.
        /// The rule (<see cref="GroundItemRules.IsAllowedToPickUp"/>) lets anyone take a stack from open ground, but only the allotment's owner or
        /// the player who dropped the stack take it from an owned allotment.
        /// This doesn't check whether the stack is within reach.
        /// </summary>
        public static bool WouldPickUp(WorldModel world, EntityId playerId, GroundItem stack, MetaTime at)
            => stack.DroppedBy != playerId && !GroundItemRules.HasExpired(world, stack, at) && GroundItemRules.IsAllowedToPickUp(world, playerId, stack);

        /// <summary>
        /// Returns the stacks that a bot standing on <paramref name="tile"/> can reach and would pick up (<see cref="WouldPickUp"/>),
        /// leaving out <paramref name="leaveOut"/>.
        /// A stack is within reach on the tile itself or on one of the eight around it (<see cref="PositionRules.AreTilesAdjacent"/>).
        /// The nearest come first, in the order that the web client offers them: the tile itself, then the four beside it, then the
        /// corners.
        /// Stacks at the same distance are in id order.
        /// </summary>
        public static List<GroundItem> PickableInReach(WorldModel world, EntityId playerId, IntVector2 tile, MetaTime at, ICollection<int> leaveOut)
        {
            List<GroundItem> inReach = new List<GroundItem>();
            foreach (GroundItem stack in world.GroundItems.Values)
            {
                if (PositionRules.AreTilesAdjacent(tile, stack.Tile) && !leaveOut.Contains(stack.Id) && WouldPickUp(world, playerId, stack, at))
                    inReach.Add(stack);
            }
            inReach.Sort((a, b) =>
            {
                int byDistance = TilesApart(tile, a.Tile).CompareTo(TilesApart(tile, b.Tile));
                return byDistance != 0 ? byDistance : a.Id.CompareTo(b.Id);
            });
            return inReach;
        }

        /// <summary>
        /// Chooses a stack to pick up from <paramref name="inReach"/>, going through the stacks in order.
        /// Returns null if none is chosen.
        /// Each stack that isn't yet in <paramref name="considered"/> is added to it, and is chosen with the probability
        /// <paramref name="chance"/>.
        /// So a bot gives each stack that it comes to one chance, and not every bot takes every stack it passes.
        /// </summary>
        public static GroundItem TryChoosePickUp(IReadOnlyList<GroundItem> inReach, ISet<int> considered, double chance, RandomPCG rnd)
        {
            foreach (GroundItem stack in inReach)
            {
                if (!considered.Add(stack.Id))
                    continue;
                if (rnd.NextDouble() < chance)
                    return stack;
            }
            return null;
        }

        /// <summary>
        /// Chooses the stack that a bot standing on <paramref name="from"/> walks to, or returns null if there is none.
        /// It is the nearest stack that the bot would pick up (<see cref="WouldPickUp"/>) within <paramref name="radius"/> steps, where
        /// a diagonal step counts as one.
        /// A tie goes to the lowest id, so bots near each other go for the same stack.
        /// Stacks already within reach are left out, because they have had their chance, and so is <paramref name="leaveOut"/>.
        /// </summary>
        public static GroundItem ChooseStackToSeek(WorldModel world, EntityId playerId, IntVector2 from, int radius, MetaTime at, IReadOnlySet<int> leaveOut)
        {
            GroundItem best      = null;
            int        bestSteps = int.MaxValue;
            foreach (GroundItem stack in world.GroundItems.Values)
            {
                int steps = StepsBetween(from, stack.Tile);
                if (steps <= 1 || steps > radius || leaveOut.Contains(stack.Id) || !WouldPickUp(world, playerId, stack, at))
                    continue;
                if (steps < bestSteps || (steps == bestSteps && stack.Id < best.Id))
                {
                    best      = stack;
                    bestSteps = steps;
                }
            }
            return best;
        }

        /// <summary>Returns how many steps apart two tiles are, where a diagonal step counts as one.</summary>
        static int StepsBetween(IntVector2 a, IntVector2 b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

        /// <summary>
        /// Returns how many tiles apart two tiles are along the rows and columns (the Manhattan distance).
        /// For the tiles within reach, that is 0 for the same tile, 1 for a tile beside it, and 2 for a corner.
        /// </summary>
        static int TilesApart(IntVector2 a, IntVector2 b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);
    }
}

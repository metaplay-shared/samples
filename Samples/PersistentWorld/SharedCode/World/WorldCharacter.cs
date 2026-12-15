using Metaplay.Core;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using System;
using System.Collections.Generic;

namespace Game.Logic
{
    /// <summary>
    /// Which way a character faces: the four directions that the character art is drawn in. On the map, y grows southwards.
    /// </summary>
    [MetaSerializable]
    public enum Facing : byte
    {
        South = 0,
        West  = 1,
        East  = 2,
        North = 3,
    }

    /// <summary>
    /// A character's route: the turning points it walks through, and when it set off from the first one.
    /// A character standing still has a route of one point.
    /// The character's position at any moment is derived from the route and the time (<see cref="CharacterMotion"/>), so nothing
    /// changes in the model while the character walks.
    /// <para>
    /// Consecutive turning points are always in a straight or diagonal line, and each leg between them is walked tile by tile at the
    /// walking speed.
    /// Free movement, which the sample leaves out to keep it simple, could keep this shape and drop the line rule.
    /// </para>
    /// </summary>
    [MetaSerializable]
    public class CharacterRoute
    {
        [MetaMember(1)] public List<IntVector2> TurningPoints { get; private set; }
        [MetaMember(2)] public MetaTime         StartedAt     { get; private set; }

        CharacterRoute() { }

        public CharacterRoute(List<IntVector2> turningPoints, MetaTime startedAt)
        {
            if (turningPoints == null || turningPoints.Count == 0)
                throw new ArgumentException("A route has at least one point", nameof(turningPoints));
            TurningPoints = turningPoints;
            StartedAt     = startedAt;
        }

        /// <summary>Returns a route that stands still on <paramref name="tile"/>, from <paramref name="since"/> on.</summary>
        public static CharacterRoute StandingAt(IntVector2 tile, MetaTime since) => new CharacterRoute(new List<IntVector2> { tile }, since);
    }

    /// <summary>
    /// A player's character in a world.
    /// The characters are in <see cref="WorldModel.Characters"/>, which is sent to clients but never saved, because a character exists
    /// only while its player is in the world.
    /// </summary>
    [MetaSerializable]
    public class WorldCharacter
    {
        [MetaMember(1)] public EntityId       PlayerId    { get; private set; }

        /// <summary>The player's name as it was when they arrived.</summary>
        [MetaMember(2)] public string         DisplayName { get; private set; }

        /// <summary>Where the character walks, and since when. See <see cref="CharacterMotion"/>.</summary>
        [MetaMember(3)] public CharacterRoute Route       { get; set; }

        /// <summary>
        /// Which way the character faced when <see cref="Route"/> started.
        /// The character keeps facing this way while the route has no steps; once it has walked, it faces the way it last stepped.
        /// Read the facing at a given moment with <see cref="CharacterMotion.PoseAt"/>.
        /// </summary>
        [MetaMember(4)] public Facing         StartFacing { get; set; }

        /// <summary>
        /// True while the player's connection is lost, or its app is paused, but its session lingers on the server, so the player may
        /// still come back.
        /// The character stays in the world, shown as away.
        /// </summary>
        [MetaMember(5)] public bool           IsAway      { get; set; }

        /// <summary>
        /// What the character wears, by item type.
        /// It is set from:
        /// <list type="bullet">
        /// <item>the outfit in the player's belongings in custody, as the character arrives (<see cref="WorldPlayerArrived"/>);</item>
        /// <item>each change of clothes in the world (<see cref="WorldWearItem"/>, <see cref="WorldTakeOffItem"/>).</item>
        /// </list>
        /// </summary>
        [MetaMember(6)] public Outfit         Outfit      { get; set; } = new Outfit();

        WorldCharacter() { }

        public WorldCharacter(EntityId playerId, string displayName, CharacterRoute route, Facing startFacing, Outfit outfit)
        {
            PlayerId    = playerId;
            DisplayName = displayName;
            Route       = route;
            StartFacing = startFacing;
            Outfit      = outfit;
        }
    }

    /// <summary>
    /// How long each step takes, from the walking speed (<see cref="GlobalConfig.WalkingSpeed"/>).
    /// A diagonal step takes about 1.4 times as long as a straight one (<see cref="RouteFinder.DiagonalStepCost"/> /
    /// <see cref="RouteFinder.StraightStepCost"/>), which is the same ratio that routes are costed by, so the cheapest route is also
    /// the quickest.
    /// The times are whole milliseconds, so that every copy of the world agrees on positions exactly.
    /// </summary>
    public readonly struct WalkTiming
    {
        public readonly int StraightStepMs;
        public readonly int DiagonalStepMs;

        public WalkTiming(int straightStepMs)
        {
            if (straightStepMs < 1)
                throw new ArgumentOutOfRangeException(nameof(straightStepMs), "A step takes at least a millisecond");
            StraightStepMs = straightStepMs;
            DiagonalStepMs = (straightStepMs * RouteFinder.DiagonalStepCost + RouteFinder.StraightStepCost / 2) / RouteFinder.StraightStepCost;
        }

        /// <summary>Returns the timing for a walking speed in tiles per second, which must be positive.</summary>
        public static WalkTiming FromSpeed(F64 tilesPerSecond)
        {
            if (tilesPerSecond <= F64.Zero)
                throw new ArgumentOutOfRangeException(nameof(tilesPerSecond), "The walking speed must be positive");
            return new WalkTiming(Math.Max(1, F64.RoundToInt(F64.FromInt(1000) / tilesPerSecond)));
        }

        /// <summary>Returns how long one step by <paramref name="step"/> (a neighbour offset) takes, in milliseconds.</summary>
        public int StepMs(IntVector2 step) => step.X != 0 && step.Y != 0 ? DiagonalStepMs : StraightStepMs;
    }

    /// <summary>Where a character is at one moment, derived from its route by <see cref="CharacterMotion.PoseAt"/>.</summary>
    public readonly struct CharacterPose
    {
        /// <summary>
        /// The position in tiles: (x, y) is the centre of tile (x, y), and between tiles, the position is in between.
        /// It is fixed-point, so it behaves deterministically; a renderer converts it to floating point to draw it.
        /// </summary>
        public readonly F64Vec2    Position;

        public readonly Facing     Facing;

        /// <summary>
        /// True while the character is walking: from the start of its route's first step to the end of its last step.
        /// </summary>
        public readonly bool       IsMoving;

        /// <summary>
        /// The tile that the character is on: the one it stands on, or, in the middle of a step, the nearer of the two.
        /// That is the tile it left, for the first half of the step, and the tile it is stepping onto, from halfway on.
        /// Rules that depend on position use this, through <see cref="PositionRules"/>.
        /// </summary>
        public readonly IntVector2 Tile;

        /// <summary>The tile that the current step started from, or the tile that the character stands on.</summary>
        public readonly IntVector2 StepFrom;

        /// <summary>
        /// The tile that the character is stepping onto, or the tile that it stands on. A new move is planned from here.
        /// </summary>
        public readonly IntVector2 StepTo;

        /// <summary>How far into the current step the character is, or zero between steps and when standing.</summary>
        public readonly MetaDuration IntoStep;

        public CharacterPose(F64Vec2 position, Facing facing, bool isMoving, IntVector2 tile, IntVector2 stepFrom, IntVector2 stepTo, MetaDuration intoStep)
        {
            Position = position;
            Facing   = facing;
            IsMoving = isMoving;
            Tile     = tile;
            StepFrom = stepFrom;
            StepTo   = stepTo;
            IntoStep = intoStep;
        }
    }

    /// <summary>
    /// Derives where a character is at any moment from its route, the route's start time and the walk timing.
    /// It uses only integer and fixed-point maths, so the server and every client get exactly the same answer.
    /// </summary>
    public static class CharacterMotion
    {
        /// <summary>
        /// Returns the facing for a step by <paramref name="step"/>.
        /// A diagonal step faces east or west.
        /// </summary>
        public static Facing FacingFor(IntVector2 step)
        {
            if (step.X > 0)
                return Facing.East;
            if (step.X < 0)
                return Facing.West;
            return step.Y < 0 ? Facing.North : Facing.South;
        }

        /// <summary>
        /// Returns the unit step from <paramref name="from"/> towards <paramref name="to"/>, which must be in a straight or diagonal
        /// line.
        /// </summary>
        public static IntVector2 UnitStep(IntVector2 from, IntVector2 to) => new IntVector2(Math.Sign(to.X - from.X), Math.Sign(to.Y - from.Y));

        /// <summary>Returns how many steps the leg from <paramref name="from"/> to <paramref name="to"/> has.</summary>
        public static int LegSteps(IntVector2 from, IntVector2 to) => Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));

        /// <summary>
        /// Returns where the character is at <paramref name="at"/>. A time before the route started counts as its start.
        /// </summary>
        public static CharacterPose PoseAt(WorldCharacter character, WalkTiming timing, MetaTime at) => PoseAt(character.Route, character.StartFacing, timing, at);

        /// <inheritdoc cref="PoseAt(WorldCharacter, WalkTiming, MetaTime)"/>
        public static CharacterPose PoseAt(CharacterRoute route, Facing startFacing, WalkTiming timing, MetaTime at)
        {
            List<IntVector2> points  = route.TurningPoints;
            long             elapsed = Math.Max(0, (at - route.StartedAt).Milliseconds);
            Facing           facing  = startFacing;

            for (int ndx = 0; ndx + 1 < points.Count; ndx++)
            {
                IntVector2 legFrom = points[ndx];
                IntVector2 step    = UnitStep(legFrom, points[ndx + 1]);
                int        stepMs  = timing.StepMs(step);
                long       legMs   = (long)LegSteps(legFrom, points[ndx + 1]) * stepMs;
                facing = FacingFor(step);

                if (elapsed < legMs)
                {
                    int        stepsDone = (int)(elapsed / stepMs);
                    int        intoStep  = (int)(elapsed % stepMs);
                    IntVector2 stepFrom  = legFrom + step * stepsDone;
                    IntVector2 stepTo    = intoStep > 0 ? stepFrom + step : stepFrom;
                    F64        fraction  = F64.Ratio(intoStep, stepMs);
                    F64Vec2    position  = stepFrom.ToF64Vec2() + fraction * step.ToF64Vec2();
                    IntVector2 tile      = 2 * intoStep >= stepMs ? stepTo : stepFrom;
                    return new CharacterPose(position, facing, isMoving: true, tile, stepFrom, stepTo, MetaDuration.FromMilliseconds(intoStep));
                }

                elapsed -= legMs;
            }

            IntVector2 end = points[points.Count - 1];
            return new CharacterPose(end.ToF64Vec2(), facing, isMoving: false, end, end, end, MetaDuration.Zero);
        }
    }
}

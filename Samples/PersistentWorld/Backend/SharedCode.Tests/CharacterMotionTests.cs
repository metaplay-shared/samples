using Metaplay.Core;
using Metaplay.Core.Math;
using NUnit.Framework;
using System.Collections.Generic;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of <see cref="CharacterMotion"/>, which works out where a character is along its route at a given time, and which way
    /// it faces.
    /// </summary>
    [TestFixture]
    public class CharacterMotionTests
    {
        static readonly MetaTime   Start  = MetaTime.FromMillisecondsSinceEpoch(1_000_000);
        static readonly WalkTiming Timing = WalkTiming.FromSpeed(F64.FromInt(4));

        static IntVector2 V(int x, int y) => new IntVector2(x, y);

        static CharacterRoute Route(params IntVector2[] points) => new CharacterRoute(new List<IntVector2>(points), Start);

        static CharacterPose PoseAfter(CharacterRoute route, long ms, Facing startFacing = Facing.South)
            => CharacterMotion.PoseAt(route, startFacing, Timing, Start + MetaDuration.FromMilliseconds(ms));

        static F64Vec2 Tiles(double x, double y) => F64Vec2.FromDouble(x, y);

        [Test]
        public void TheTiming_FollowsTheWalkingSpeed_AndDiagonalsTakeLonger()
        {
            Assert.That(Timing.StraightStepMs, Is.EqualTo(250));
            Assert.That(Timing.DiagonalStepMs, Is.EqualTo(350));
            Assert.That(WalkTiming.FromSpeed(F64.Ratio10(25)).StraightStepMs, Is.EqualTo(400));
            Assert.That(WalkTiming.FromSpeed(F64.FromInt(3)).StraightStepMs, Is.EqualTo(333));
            Assert.That(WalkTiming.FromSpeed(F64.FromInt(3)).DiagonalStepMs, Is.EqualTo(466));
        }

        [Test]
        public void AlongAStraightLeg_TheCharacterMovesTileByTile()
        {
            CharacterRoute route = Route(V(0, 0), V(4, 0));

            CharacterPose atStart = PoseAfter(route, 0);
            Assert.That(atStart.Position, Is.EqualTo(Tiles(0, 0)));
            Assert.That(atStart.IsMoving, Is.True);
            Assert.That(atStart.StepFrom, Is.EqualTo(atStart.StepTo), "on a tile, not between two");
            Assert.That(atStart.Facing, Is.EqualTo(Facing.East));

            CharacterPose midStep = PoseAfter(route, 375);
            Assert.That(midStep.Position, Is.EqualTo(Tiles(1.5, 0)));
            Assert.That(midStep.StepFrom, Is.EqualTo(V(1, 0)));
            Assert.That(midStep.StepTo, Is.EqualTo(V(2, 0)));
            Assert.That(midStep.IntoStep, Is.EqualTo(MetaDuration.FromMilliseconds(125)));

            CharacterPose onATile = PoseAfter(route, 500);
            Assert.That(onATile.Position, Is.EqualTo(Tiles(2, 0)));
            Assert.That(onATile.StepTo, Is.EqualTo(V(2, 0)));
            Assert.That(onATile.StepFrom, Is.EqualTo(onATile.StepTo), "on a tile, not between two");
        }

        [Test]
        public void MidStep_TheCharacterIsOnTheNearerTile()
        {
            CharacterRoute route = Route(V(0, 0), V(0, 2));

            Assert.That(PoseAfter(route, 124).Tile, Is.EqualTo(V(0, 0)));
            Assert.That(PoseAfter(route, 125).Tile, Is.EqualTo(V(0, 1)), "from halfway, the tile being stepped onto");
            Assert.That(PoseAfter(route, 249).Tile, Is.EqualTo(V(0, 1)));
        }

        [Test]
        public void AtTheEnd_TheCharacterStands_FacingTheWayItLastStepped()
        {
            CharacterRoute route = Route(V(0, 0), V(4, 0), V(4, 2));

            Assert.That(TestModels.RouteDuration(route, Timing), Is.EqualTo(MetaDuration.FromMilliseconds(6 * 250)));

            foreach (long ms in new long[] { 1500, 1501, 100_000 })
            {
                CharacterPose pose = PoseAfter(route, ms, startFacing: Facing.West);
                Assert.That(pose.Position, Is.EqualTo(Tiles(4, 2)));
                Assert.That(pose.Tile, Is.EqualTo(V(4, 2)));
                Assert.That(pose.IsMoving, Is.False);
                Assert.That(pose.Facing, Is.EqualTo(Facing.South));
            }
        }

        [Test]
        public void OnALaterLeg_TheCharacterFollowsThatLeg()
        {
            CharacterRoute route = Route(V(0, 0), V(2, 0), V(2, 2));

            CharacterPose pose = PoseAfter(route, 600);

            Assert.That(pose.Position, Is.EqualTo(new F64Vec2(F64.FromInt(2), F64.Ratio(2, 5))));
            Assert.That(pose.Facing, Is.EqualTo(Facing.South));
            Assert.That(pose.StepFrom, Is.EqualTo(V(2, 0)));
            Assert.That(pose.StepTo, Is.EqualTo(V(2, 1)));
        }

        [Test]
        public void ADiagonalStep_TakesItsLongerTime()
        {
            CharacterRoute route = Route(V(5, 5), V(3, 3));

            Assert.That(TestModels.RouteDuration(route, Timing), Is.EqualTo(MetaDuration.FromMilliseconds(700)));
            Assert.That(PoseAfter(route, 350).Position, Is.EqualTo(Tiles(4, 4)));
            Assert.That(PoseAfter(route, 175).Position, Is.EqualTo(Tiles(4.5, 4.5)));
            Assert.That(PoseAfter(route, 700).IsMoving, Is.False);
        }

        [Test]
        public void TheFacing_IsTheStepsDirection_AndDiagonalsFaceSideways()
        {
            Assert.That(CharacterMotion.FacingFor(V(0, 1)), Is.EqualTo(Facing.South));
            Assert.That(CharacterMotion.FacingFor(V(0, -1)), Is.EqualTo(Facing.North));
            Assert.That(CharacterMotion.FacingFor(V(1, 0)), Is.EqualTo(Facing.East));
            Assert.That(CharacterMotion.FacingFor(V(-1, 0)), Is.EqualTo(Facing.West));
            Assert.That(CharacterMotion.FacingFor(V(1, -1)), Is.EqualTo(Facing.East));
            Assert.That(CharacterMotion.FacingFor(V(1, 1)), Is.EqualTo(Facing.East));
            Assert.That(CharacterMotion.FacingFor(V(-1, 1)), Is.EqualTo(Facing.West));
            Assert.That(CharacterMotion.FacingFor(V(-1, -1)), Is.EqualTo(Facing.West));

            Assert.That(PoseAfter(Route(V(3, 3), V(3, 0)), 100).Facing, Is.EqualTo(Facing.North));
            Assert.That(PoseAfter(Route(V(3, 3), V(0, 0)), 100).Facing, Is.EqualTo(Facing.West));
        }

        [Test]
        public void AStandingCharacter_KeepsItsFacing_AndIsNotMoving()
        {
            CharacterRoute route = CharacterRoute.StandingAt(V(7, 8), Start);

            CharacterPose pose = PoseAfter(route, 10_000, startFacing: Facing.North);

            Assert.That(pose.Position, Is.EqualTo(Tiles(7, 8)));
            Assert.That(pose.Facing, Is.EqualTo(Facing.North));
            Assert.That(pose.IsMoving, Is.False);
            Assert.That(pose.StepTo, Is.EqualTo(V(7, 8)));
        }

        [Test]
        public void BeforeTheRouteStarts_TheCharacterIsAtItsStart()
        {
            CharacterRoute route = Route(V(0, 0), V(4, 0));

            CharacterPose pose = CharacterMotion.PoseAt(route, Facing.South, Timing, Start - MetaDuration.FromMilliseconds(500));

            Assert.That(pose.Position, Is.EqualTo(Tiles(0, 0)));
            Assert.That(pose.Tile, Is.EqualTo(V(0, 0)));
        }
    }
}

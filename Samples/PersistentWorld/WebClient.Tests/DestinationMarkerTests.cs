using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Math;
using WebClient.Components;

namespace WebClient.Tests
{
    /// <summary>
    /// Tests of the "destination marker" (<see cref="DestinationMarker"/>), which shows on the map where the player last told their
    /// character to walk.
    /// </summary>
    [TestFixture]
    public class DestinationMarkerTests
    {
        static IntVector2 V(int x, int y) => new IntVector2(x, y);

        static CharacterPose Standing(IntVector2 tile) => new CharacterPose(F64Vec2.FromInt(tile.X, tile.Y), Facing.South, isMoving: false, tile, tile, tile, MetaDuration.Zero);

        static CharacterPose Walking(IntVector2 tile) => new CharacterPose(F64Vec2.FromInt(tile.X, tile.Y), Facing.East, isMoving: true, tile, tile, tile + V(1, 0), MetaDuration.FromMilliseconds(10));

        [Test]
        public void ATap_IsMarked()
        {
            DestinationMarker marker = new DestinationMarker();

            marker.Tap(V(3, 4));

            Assert.That(marker.Destination, Is.EqualTo(V(3, 4)));
        }

        [Test]
        public void NothingIsMarked_WithoutATap()
        {
            Assert.That(new DestinationMarker().Destination, Is.Null);
        }

        [Test]
        public void TheMarker_GoesWhenTheCharacterStandsOnIt()
        {
            DestinationMarker marker = new DestinationMarker();
            marker.Tap(V(3, 4));

            marker.OnCharacterAt(Standing(V(0, 0)));
            Assert.That(marker.Destination, Is.EqualTo(V(3, 4)), "not there yet");
            marker.OnCharacterAt(Walking(V(3, 4)));
            Assert.That(marker.Destination, Is.EqualTo(V(3, 4)), "passing over the tile isn't arriving");

            marker.OnCharacterAt(Standing(V(3, 4)));
            Assert.That(marker.Destination, Is.Null);
        }

        [Test]
        public void TheMarker_Stays_WhileTheCharacterStandsElsewhere()
        {
            // The move's answer is a round trip away, so the character may stand where it was for a while.
            DestinationMarker marker = new DestinationMarker();
            marker.Tap(V(3, 4));

            marker.OnCharacterAt(Standing(V(0, 0)));

            Assert.That(marker.Destination, Is.EqualTo(V(3, 4)));
        }

        [Test]
        public void TheMarker_Stays_OnALongWalk()
        {
            DestinationMarker marker = new DestinationMarker();
            marker.Tap(V(30, 4));

            marker.OnCharacterAt(Walking(V(10, 4)));

            Assert.That(marker.Destination, Is.EqualTo(V(30, 4)));
        }

        [Test]
        public void ANewTap_MovesTheMarker()
        {
            DestinationMarker marker = new DestinationMarker();
            marker.Tap(V(3, 4));

            marker.Tap(V(5, 1));
            marker.OnCharacterAt(Standing(V(3, 4)));

            Assert.That(marker.Destination, Is.EqualTo(V(5, 1)));
        }

        [Test]
        public void ARefusal_OfTheLatestTap_ClearsTheMarker_AndIsReported()
        {
            DestinationMarker marker = new DestinationMarker();
            marker.Tap(V(3, 4));

            Assert.That(marker.OnMoveRefused(V(3, 4)), Is.True);
            Assert.That(marker.Destination, Is.Null);
        }

        [Test]
        public void ARefusal_OfAnOlderTap_IsIgnored()
        {
            DestinationMarker marker = new DestinationMarker();
            marker.Tap(V(3, 4));
            marker.Tap(V(5, 1));

            Assert.That(marker.OnMoveRefused(V(3, 4)), Is.False);
            Assert.That(marker.Destination, Is.EqualTo(V(5, 1)));
        }
    }
}

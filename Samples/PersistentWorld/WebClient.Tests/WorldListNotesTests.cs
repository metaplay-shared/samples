using Game.Logic;
using Metaplay.Core;
using WebClient.Components;

namespace WebClient.Tests
{
    /// <summary>
    /// Tests the notes that the world list shows when a join or the session's rejoin didn't work (<see cref="WorldListNotes"/>), for a
    /// world that is updating to a new game config.
    /// </summary>
    [TestFixture]
    public class WorldListNotesTests
    {
        static readonly EntityId World = EntityId.Create(EntityKindGame.World, 7);

        [Test]
        public void AClearingThatIsUpdating_AsksThePlayerToTryAgain()
        {
            WorldJoinFailed failed = new WorldJoinFailed(World, WorldJoinFailure.WorldUpdating, "Fernhollow");
            Assert.That(WorldListNotes.JoinFailureText(failed), Is.EqualTo("This clearing is updating. Try again in a moment."));
            Assert.That(WorldListNotes.RejoinFailureText("Fernhollow", WorldJoinFailure.WorldUpdating),
                Is.EqualTo("You couldn't go back to Fernhollow: it's updating. Try again in a moment."));
        }

        [Test]
        public void NoFailure_HasNoNote()
        {
            Assert.That(WorldListNotes.JoinFailureText(null), Is.Null);
        }
    }
}

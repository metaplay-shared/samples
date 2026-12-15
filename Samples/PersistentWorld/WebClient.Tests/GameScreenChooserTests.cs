using System.Collections.Generic;
using WebClient.Services;

namespace WebClient.Tests
{
    /// <summary>
    /// Tests the web client's choice of screen (<see cref="GameScreenChooser"/>).
    /// <list type="bullet">
    /// <item>The home view shows only once "custody" has ended in the client's own model, meaning that all of the player's belongings
    /// are back home.</item>
    /// <item>While the belongings are on their way home from a world, the client shows the leaving state, however long that takes.</item>
    /// <item>A world that the player chose from the home view shows the entering screen, from the choice until the player's
    /// character is in the world, however long that takes.
    /// A request that fails ends it at the home view.</item>
    /// <item>A session that takes the player back into the world that the player's last session ended in (a "rejoin") shows the
    /// rejoin state until the player is in the world, or the rejoin has failed.</item>
    /// </list>
    /// </summary>
    [TestFixture]
    public class GameScreenChooserTests
    {
        [Test]
        public void OutOfAWorld_WithEverythingHome_ShowsTheHomeView()
        {
            Assert.That(GameScreenChooser.Choose(WorldSlotPhase.None, allHome: true), Is.EqualTo(GameScreen.Home));
        }

        [Test]
        public void Leaving_ShowsTheLeavingState_UntilTheBelongingsAreHome_ThenTheHomeView()
        {
            Assert.That(GameScreenChooser.Choose(WorldSlotPhase.Active, allHome: false), Is.EqualTo(GameScreen.World));
            Assert.That(GameScreenChooser.Choose(WorldSlotPhase.None, allHome: false), Is.EqualTo(GameScreen.Leaving));
            Assert.That(GameScreenChooser.Choose(WorldSlotPhase.None, allHome: true), Is.EqualTo(GameScreen.Home));
        }

        /// <summary>
        /// A world that the player chose from the home view shows the entering screen from the choice until the player's character is
        /// in the world.
        /// That is while the request waits for its answer, while the world loads, and then while it waits for the world to accept the
        /// player's belongings, which have left home by then.
        /// </summary>
        [Test]
        public void AWorldThePlayerChose_ShowsTheEnteringScreen_FromTheChoice_UntilTheirCharacterArrives()
        {
            Assert.That(GameScreenChooser.Choose(WorldSlotPhase.None, allHome: true, entering: true), Is.EqualTo(GameScreen.Entering),
                "the request is on its way");
            Assert.That(GameScreenChooser.Choose(WorldSlotPhase.Loading, allHome: true, entering: true), Is.EqualTo(GameScreen.Entering));
            Assert.That(GameScreenChooser.Choose(WorldSlotPhase.Loading, allHome: false, entering: true), Is.EqualTo(GameScreen.Entering),
                "the belongings are checked in, and the world hasn't accepted them yet");
            Assert.That(GameScreenChooser.Choose(WorldSlotPhase.Active, allHome: false), Is.EqualTo(GameScreen.World));
        }

        /// <summary>
        /// A request to go into a world that fails ends the entering screen, and the home view comes back, which says why.
        /// </summary>
        [Test]
        public void ARequestThatFails_EndsTheEnteringScreen_AtTheHomeView()
        {
            Assert.That(GameScreenChooser.Choose(WorldSlotPhase.None, allHome: true, entering: true), Is.EqualTo(GameScreen.Entering));
            Assert.That(GameScreenChooser.Choose(WorldSlotPhase.None, allHome: true), Is.EqualTo(GameScreen.Home));
        }

        /// <summary>
        /// A session always starts outside any world.
        /// The player may have left a world before the last session ended, with the belongings it had in custody still on their way home.
        /// A session that isn't taking the player back into that world shows the leaving state until the belongings are home, and then
        /// the home view.
        /// </summary>
        [Test]
        public void ASessionStartingWhileAWorldHasTheBelongingsInCustody_WithNoRejoin_ShowsLeaving_ThenTheHomeView()
        {
            Assert.That(GameScreenChooser.Choose(WorldSlotPhase.None, allHome: false), Is.EqualTo(GameScreen.Leaving));
            Assert.That(GameScreenChooser.Choose(WorldSlotPhase.None, allHome: true), Is.EqualTo(GameScreen.Home));
        }

        /// <summary>
        /// A session that takes the player back into the world that the player's last session ended in shows the rejoin state
        /// throughout: while the belongings are on their way home, after they arrive and the join is on its way, while the world
        /// loads, and while it waits for the world to accept the belongings.
        /// It never shows the leaving state or the home view.
        /// </summary>
        [Test]
        public void ARejoin_ShowsTheRejoinState_ThroughTheWaitForTheBelongings_TheJoin_AndTheLoading_ThenTheWorld()
        {
            List<GameScreen> seen = new List<GameScreen>();
            void See(WorldSlotPhase world, bool allHome)
            {
                GameScreen screen = GameScreenChooser.Choose(world, allHome, rejoining: world != WorldSlotPhase.Active);
                if (seen.Count == 0 || seen[^1] != screen)
                    seen.Add(screen);
            }

            See(WorldSlotPhase.None,    allHome: false);  // The session has started; the world still has the belongings in custody.
            See(WorldSlotPhase.None,    allHome: true);   // The belongings are home, so the join goes out.
            See(WorldSlotPhase.Loading, allHome: true);
            See(WorldSlotPhase.Loading, allHome: false);  // The belongings are checked in to the world again, and not yet accepted.
            See(WorldSlotPhase.Active,  allHome: false);  // The world accepts them, and the player's character arrives.

            Assert.That(seen, Is.EqualTo(new[] { GameScreen.Rejoining, GameScreen.World }));
        }

        /// <summary>
        /// A rejoin that failed ends with the belongings home and the player in no world.
        /// The client then shows the home view, which says why.
        /// </summary>
        [Test]
        public void ARejoinThatFailed_ShowsTheHomeView()
        {
            Assert.That(GameScreenChooser.Choose(WorldSlotPhase.None, allHome: true, rejoining: true), Is.EqualTo(GameScreen.Rejoining));
            Assert.That(GameScreenChooser.Choose(WorldSlotPhase.None, allHome: true, rejoining: false), Is.EqualTo(GameScreen.Home));
        }
    }
}

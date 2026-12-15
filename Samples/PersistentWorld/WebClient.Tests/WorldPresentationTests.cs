using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Math;
using WebClient.Components.Map;

namespace WebClient.Tests
{
    /// <summary>
    /// Tests of how a client draws the characters in a world (<see cref="WorldPresentation"/>): where each one is at a given moment,
    /// which way it faces, and whether it is the player's own character or away.
    /// The tests make the characters themselves, each on a route of its own, with a walking speed of the tests' own.
    /// So they need no world and no config.
    /// </summary>
    [TestFixture]
    public class WorldPresentationTests
    {
        static readonly MetaTime   T0    = MetaTime.FromMillisecondsSinceEpoch(1_700_000_000_000);
        static readonly EntityId   Alice = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId   Bob   = EntityId.Create(EntityKindCore.Player, 2);

        /// <summary>The tile that the characters stand on, or start walking from.</summary>
        static readonly IntVector2 Start = new IntVector2(5, 5);

        /// <summary>The walking speed: a straight step takes 400 ms.</summary>
        static readonly WalkTiming Timing = new WalkTiming(straightStepMs: 400);

        static IntVector2 V(int x, int y) => new IntVector2(x, y);

        /// <summary>
        /// Returns a character that has stood on <see cref="Start"/> since <see cref="T0"/>, facing south, as a character does when it
        /// arrives in a world.
        /// </summary>
        static WorldCharacter Standing(EntityId playerId, string name)
            => new WorldCharacter(playerId, name, CharacterRoute.StandingAt(Start, T0), Facing.South, new Outfit());

        [Test]
        public void AStandingCharacter_IsDrawnAtTheCentreOfItsTile()
        {
            CharacterOnMap alice = CharactersAt(new[] { Standing(Alice, "Alice") }, Alice, T0).Single();

            Assert.That(alice.PlayerId, Is.EqualTo(Alice));
            Assert.That(alice.Name, Is.EqualTo("Alice"));
            Assert.That(alice.X, Is.EqualTo(Start.X + 0.5));
            Assert.That(alice.Y, Is.EqualTo(Start.Y + 0.5));
            Assert.That(alice.Tile, Is.EqualTo(Start));
            Assert.That(alice.Facing, Is.EqualTo(Facing.South));
            Assert.That(alice.IsLocal, Is.True);
            Assert.That(alice.IsAway, Is.False);
            Assert.That(alice.IsMoving, Is.False);
        }

        [Test]
        public void AWalkingCharacter_IsDrawnBetweenTiles_AtTheGivenTime_NotTheModelsTime()
        {
            // Alice sets off east at T0, the model's time when her move ran.
            WorldCharacter walker = Standing(Alice, "Alice");
            walker.Route = new CharacterRoute(new List<IntVector2> { Start, Start + V(3, 0) }, T0);

            // Look a step and a half into the walk, at a time that is later than the model's time.
            MetaTime       at    = T0 + MetaDuration.FromMilliseconds(Timing.StraightStepMs + Timing.StraightStepMs / 2);
            CharacterOnMap alice = CharactersAt(new[] { walker }, Alice, at).Single();

            Assert.That(alice.X, Is.EqualTo(Start.X + 1.5 + 0.5).Within(0.001));
            Assert.That(alice.Y, Is.EqualTo(Start.Y + 0.5));
            Assert.That(alice.Facing, Is.EqualTo(Facing.East));
            Assert.That(alice.IsMoving, Is.True);
            Assert.That(alice.Tile, Is.EqualTo(Start + V(2, 0)), "halfway, it is on the tile it steps onto");
        }

        [Test]
        public void OnlyThePlayersOwnCharacter_IsLocal_AndAwayIsShown()
        {
            WorldCharacter bob = Standing(Bob, "Bob");
            bob.IsAway = true;

            List<CharacterOnMap> seenByBob = CharactersAt(new[] { Standing(Alice, "Alice"), bob }, Bob, T0);

            Assert.That(seenByBob.Select(c => c.PlayerId), Is.EqualTo(new[] { Alice, Bob }));
            Assert.That(seenByBob.Select(c => c.IsLocal), Is.EqualTo(new[] { false, true }));
            Assert.That(seenByBob.Select(c => c.IsAway), Is.EqualTo(new[] { false, true }));
        }

        [Test]
        public void NobodyIsLocal_ForAPlayerWhoIsntThere()
        {
            Assert.That(CharactersAt(new[] { Standing(Alice, "Alice") }, Bob, T0).Single().IsLocal, Is.False);
        }

        /// <summary>
        /// Returns each of <paramref name="characters"/> as the client of <paramref name="localPlayerId"/> draws it at
        /// <paramref name="at"/>, in the same order.
        /// </summary>
        static List<CharacterOnMap> CharactersAt(IEnumerable<WorldCharacter> characters, EntityId localPlayerId, MetaTime at)
            => characters
                .Select(character => WorldPresentation.CharacterAt(character, CharacterMotion.PoseAt(character, Timing, at), localPlayerId))
                .ToList();
    }
}

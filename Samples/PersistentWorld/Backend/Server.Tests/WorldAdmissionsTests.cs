using Game.Server.World;
using Metaplay.Core;
using NUnit.Framework;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of <see cref="WorldAdmissions"/>, the world's actor's record of who has a place in the world.
    /// It records the "reservations", the places that the world keeps for sessions that are joining but haven't subscribed yet, which session of
    /// each player is the one currently in the world, and whether that session's character has arrived, which it does once the world
    /// accepts the player's check-in.
    /// Each place has a custody token of its own, which the world makes for the join (<see cref="WorldCustody.NewToken"/>), so
    /// overlapping sessions of the same player never take each other's places, and a check-in counts only the place or the session of its
    /// own join.
    /// The last tests check that the places count against the world's capacity (<see cref="WorldModel.CanAdmit"/>), whose own rules
    /// <c>WorldCapacityTests</c> covers.
    /// </summary>
    [TestFixture]
    public class WorldAdmissionsTests
    {
        static readonly EntityId     Alice               = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId     Bob                 = EntityId.Create(EntityKindCore.Player, 2);
        static readonly EntityId     World               = EntityId.Create(EntityKindGame.World, 7);
        static readonly MetaDuration ReservationDuration = MetaDuration.FromSeconds(30);
        static readonly MetaTime     Start               = MetaTime.FromDateTime(new System.DateTime(2026, 9, 28, 12, 0, 0, System.DateTimeKind.Utc));

        /// <summary>The world's custody, which makes the tokens for the places, as the world's actor does for each join.</summary>
        WorldCustody _custody;

        [OneTimeSetUp]
        public async Task LoadConfig() => await TestModels.LoadConfigAsync();

        [SetUp]
        public void SetUp()
        {
            _custody = new WorldCustody();
            _custody.StartNewEpoch(Start);
        }

        static WorldAdmissions CreateAdmissions() => new WorldAdmissions(ReservationDuration);

        /// <summary>
        /// Reserves a place for the player, as the world's actor does for a join: under a new custody token that the world makes.
        /// Returns the token.
        /// </summary>
        CustodyToken Reserve(WorldAdmissions admissions, EntityId playerId, string playerName, MetaTime now)
        {
            CustodyToken token = _custody.NewToken(playerId, World);
            admissions.Reserve(token, playerName, now, wakelock: null);
            return token;
        }

        [Test]
        public void Reservation_IsTakenByASessionWithItsToken()
        {
            WorldAdmissions admissions = CreateAdmissions();
            CustodyToken    token      = Reserve(admissions, Alice, "Alice", Start);

            bool entered = admissions.TryEnter(token, Start + MetaDuration.FromSeconds(1));

            Assert.That(entered, Is.True);
            Assert.That(admissions.IsReserved(token), Is.False);
            Assert.That(admissions.NumPlayersInSession, Is.EqualTo(1));
            Assert.That(admissions.HasSessionWaitingForCheckIn(token), Is.True, "the session waits for its check-in");
        }

        [Test]
        public void SessionWithoutAValidToken_IsRefused()
        {
            WorldAdmissions admissions = CreateAdmissions();
            CustodyToken    token      = Reserve(admissions, Alice, "Alice", Start);

            Assert.That(admissions.TryEnter(_custody.NewToken(Alice, World), Start), Is.False, "a token with no reservation");
            Assert.That(admissions.TryEnter(null, Start), Is.False, "no token");
            Assert.That(admissions.IsReserved(token), Is.True, "a refused session does not use up the place");
        }

        [Test]
        public void Reservation_CanBeTakenOnlyOnce()
        {
            WorldAdmissions admissions = CreateAdmissions();
            CustodyToken    token      = Reserve(admissions, Alice, "Alice", Start);
            admissions.TryEnter(token, Start);

            Assert.That(admissions.TryEnter(token, Start), Is.False);
        }

        [Test]
        public void Reservation_Lapses_AfterItsDuration()
        {
            WorldAdmissions admissions = CreateAdmissions();
            CustodyToken    token      = Reserve(admissions, Alice, "Alice", Start);
            MetaTime        late       = Start + ReservationDuration + MetaDuration.FromSeconds(1);

            Assert.That(admissions.TryEnter(token, late), Is.False);

            admissions.RemoveExpired(late);
            Assert.That(admissions.IsReserved(token), Is.False);
            Assert.That(admissions.NumReservations, Is.EqualTo(0));
        }

        [Test]
        public void RemoveExpired_KeepsReservationsThatHaventLapsed()
        {
            WorldAdmissions admissions = CreateAdmissions();
            CustodyToken    oldToken   = Reserve(admissions, Alice, "Alice", Start);
            CustodyToken    newToken   = Reserve(admissions, Bob, "Bob", Start + MetaDuration.FromSeconds(20));

            admissions.RemoveExpired(Start + MetaDuration.FromSeconds(40));

            Assert.That(admissions.IsReserved(oldToken), Is.False);
            Assert.That(admissions.IsReserved(newToken), Is.True);
        }

        [Test]
        public void SessionEnd_TakesThePlayerOutOfTheWorld()
        {
            WorldAdmissions admissions = CreateAdmissions();
            CustodyToken    token      = Reserve(admissions, Alice, "Alice", Start);
            admissions.TryEnter(token, Start);

            Assert.That(admissions.EndSession(token), Is.True);
            Assert.That(admissions.NumPlayersInSession, Is.EqualTo(0));
        }

        [Test]
        public void OldSessionEndingAfterTheReconnectedOneEntered_LeavesTheNewSessionInTheWorld()
        {
            // The player reconnects, and the world handles the new session's join and subscription before it hears that the old
            // session ended.
            WorldAdmissions admissions = CreateAdmissions();
            CustodyToken    oldToken   = Reserve(admissions, Alice, "Alice", Start);
            admissions.TryEnter(oldToken, Start);
            CustodyToken    newToken   = Reserve(admissions, Alice, "Alice", Start + MetaDuration.FromSeconds(5));
            admissions.TryEnter(newToken, Start + MetaDuration.FromSeconds(5));

            Assert.That(admissions.EndSession(oldToken), Is.False, "the old session no longer counts");
            Assert.That(admissions.NumPlayersInSession, Is.EqualTo(1));
            Assert.That(admissions.EndSession(newToken), Is.True);
        }

        [Test]
        public void OnlyThePlayersLatestSession_IsTheirCurrentOne()
        {
            // The world's actor uses this to decide whether a session's connection status counts for the player, i.e. whether their
            // character is shown as away.
            // So an old session that a newer one has replaced has no say.
            WorldAdmissions admissions = CreateAdmissions();
            CustodyToken    oldToken   = Reserve(admissions, Alice, "Alice", Start);
            Assert.That(admissions.IsCurrentSession(oldToken), Is.False, "a reservation is not a session yet");
            admissions.TryEnter(oldToken, Start);
            Assert.That(admissions.IsCurrentSession(oldToken), Is.True);

            CustodyToken newToken = Reserve(admissions, Alice, "Alice", Start);
            admissions.TryEnter(newToken, Start);
            Assert.That(admissions.IsCurrentSession(oldToken), Is.False);
            Assert.That(admissions.IsCurrentSession(newToken), Is.True);

            admissions.EndSession(newToken);
            Assert.That(admissions.IsCurrentSession(newToken), Is.False);
        }

        [Test]
        public void OldSessionEndingBeforeTheNewOneEnters_KeepsTheNewPlace()
        {
            // The player rejoins the same world: the new place is reserved, then the old session's subscription ends, and then the new
            // session subscribes.
            WorldAdmissions admissions = CreateAdmissions();
            CustodyToken    oldToken   = Reserve(admissions, Alice, "Alice", Start);
            admissions.TryEnter(oldToken, Start);
            CustodyToken    newToken   = Reserve(admissions, Alice, "Alice", Start + MetaDuration.FromSeconds(5));

            Assert.That(admissions.EndSession(oldToken), Is.True);
            Assert.That(admissions.IsReserved(newToken), Is.True);
            Assert.That(admissions.TryEnter(newToken, Start + MetaDuration.FromSeconds(6)), Is.True);
        }

        [Test]
        public void RapidJoins_EachSessionTakesOnlyItsOwnPlace()
        {
            // The player joins world A, then world B, then world A again, in quick succession.
            // So world A has two places reserved for the player, and the session that finally subscribes carries the second token.
            WorldAdmissions worldA      = CreateAdmissions();
            CustodyToken    firstToken  = Reserve(worldA, Alice, "Alice", Start);
            CustodyToken    secondToken = Reserve(worldA, Alice, "Alice", Start + MetaDuration.FromSeconds(1));

            Assert.That(worldA.TryEnter(secondToken, Start + MetaDuration.FromSeconds(2)), Is.True);
            Assert.That(worldA.IsReserved(firstToken), Is.True, "the first join's place is left to lapse");
            Assert.That(worldA.EndSession(firstToken), Is.False, "a token no session entered with ends nothing");
            Assert.That(worldA.NumPlayersInSession, Is.EqualTo(1));
        }

        [Test]
        public void Tokens_AreDistinct()
        {
            WorldAdmissions admissions = CreateAdmissions();

            CustodyToken first  = Reserve(admissions, Alice, "Alice", Start);
            CustodyToken second = Reserve(admissions, Alice, "Alice", Start);

            Assert.That(second, Is.Not.EqualTo(first));
            Assert.That(admissions.NumReservations, Is.EqualTo(2));
        }

        /// <summary>
        /// The place of a join counts for the check-in of that join, from when it is reserved until its session ends, and for no other
        /// check-in: not one of another join of the same player.
        /// </summary>
        [Test]
        public void APlace_CountsForItsOwnJoinsCheckIn_WhileReservedAndWhileItsSessionIsCurrent()
        {
            WorldAdmissions admissions = CreateAdmissions();
            CustodyToken    token      = Reserve(admissions, Alice, "Alice", Start);
            CustodyToken    other      = _custody.NewToken(Alice, World);

            Assert.That(admissions.HasPlaceForCustody(token), Is.True, "reserved");
            Assert.That(admissions.HasPlaceForCustody(other), Is.False, "another join's token");
            Assert.That(admissions.HasPlaceForCustody(null), Is.False, "no token");

            admissions.TryEnter(token, Start);
            Assert.That(admissions.HasPlaceForCustody(token), Is.True, "the session that took it");

            admissions.EndSession(token);
            Assert.That(admissions.HasPlaceForCustody(token), Is.False, "the session has ended");
        }

        /// <summary>
        /// A place that lapses, or a session that a newer one of the same player replaces, no longer counts for its join's check-in.
        /// The newer join's place counts only for its own.
        /// </summary>
        [Test]
        public void APlace_StopsCounting_WhenItLapses_OrANewerSessionReplacesIt()
        {
            WorldAdmissions admissions = CreateAdmissions();
            CustodyToken    lapsing    = Reserve(admissions, Alice, "Alice", Start);
            admissions.RemoveExpired(Start + ReservationDuration + MetaDuration.FromSeconds(1));
            Assert.That(admissions.HasPlaceForCustody(lapsing), Is.False, "lapsed");

            MetaTime     later    = Start + MetaDuration.FromMinutes(1);
            CustodyToken replaced = Reserve(admissions, Alice, "Alice", later);
            admissions.TryEnter(replaced, later);
            CustodyToken current  = Reserve(admissions, Alice, "Alice", later);
            admissions.TryEnter(current, later);

            Assert.That(admissions.HasPlaceForCustody(replaced), Is.False, "replaced by a newer session");
            Assert.That(admissions.HasPlaceForCustody(current), Is.True);
            Assert.That(admissions.HasPlaceForCustody(lapsing), Is.False, "the newer join's place doesn't count for an earlier join");
        }

        // ---- Arriving once the world accepts the check-in ----

        /// <summary>
        /// A session that has entered waits for the world to accept its check-in, still taking up room.
        /// Its character then arrives once, with the name that its place was reserved with, and the session stays the player's current one.
        /// </summary>
        [Test]
        public void AWaitingSession_ArrivesOnce_WithTheNameItsPlaceWasReservedWith()
        {
            WorldAdmissions admissions = CreateAdmissions();
            CustodyToken    token      = Reserve(admissions, Alice, "Alice", Start);
            admissions.TryEnter(token, Start);
            Assert.That(admissions.IterateOccupants(), Is.EqualTo(new[] { Alice }), "a waiting session takes up room");

            Assert.That(admissions.TryArrive(token, out string name, out bool isAway), Is.True);
            Assert.That(name, Is.EqualTo("Alice"));
            Assert.That(isAway, Is.False);
            Assert.That(admissions.HasSessionWaitingForCheckIn(token), Is.False);
            Assert.That(admissions.IsCurrentSession(token), Is.True);
            Assert.That(admissions.IterateOccupants(), Is.EqualTo(new[] { Alice }));
            Assert.That(admissions.TryArrive(token, out string _, out bool _), Is.False, "the character has already arrived");
        }

        /// <summary>
        /// Only the player's current session, with the token that the check-in was accepted under, arrives: not a place that no session has
        /// taken yet, not a session of another join, and not one that a newer session has replaced.
        /// </summary>
        [Test]
        public void OnlyTheCurrentSession_OfTheCheckInsJoin_Arrives()
        {
            WorldAdmissions admissions = CreateAdmissions();
            CustodyToken    token      = Reserve(admissions, Alice, "Alice", Start);
            Assert.That(admissions.TryArrive(token, out string _, out bool _), Is.False, "no session has taken the place yet");

            admissions.TryEnter(token, Start);
            Assert.That(admissions.TryArrive(_custody.NewToken(Alice, World), out string _, out bool _), Is.False, "another join's token");

            CustodyToken newer = Reserve(admissions, Alice, "Alice", Start);
            admissions.TryEnter(newer, Start);
            Assert.That(admissions.TryArrive(token, out string _, out bool _), Is.False, "replaced by a newer session");
            Assert.That(admissions.TryArrive(newer, out string _, out bool _), Is.True);
        }

        /// <summary>
        /// The world records whether a waiting session's client is away, and the character arrives away only if it is away as it
        /// arrives.
        /// Once the character has arrived, the character itself says whether it is away, so the record no longer takes the change.
        /// </summary>
        [Test]
        public void AWaitingSession_ArrivesAway_OnlyIfItsClientIsAwayAsItArrives()
        {
            WorldAdmissions admissions = CreateAdmissions();
            CustodyToken    alices     = Reserve(admissions, Alice, "Alice", Start);
            CustodyToken    bobs       = Reserve(admissions, Bob, "Bob", Start);
            admissions.TryEnter(alices, Start);
            admissions.TryEnter(bobs, Start);

            Assert.That(admissions.SetAwayWhileHasSessionWaitingForCheckIn(alices, isAway: true), Is.True);
            Assert.That(admissions.SetAwayWhileHasSessionWaitingForCheckIn(bobs, isAway: true), Is.True);
            Assert.That(admissions.SetAwayWhileHasSessionWaitingForCheckIn(bobs, isAway: false), Is.True, "Bob comes back before he arrives");

            Assert.That(admissions.TryArrive(alices, out string _, out bool aliceAway), Is.True);
            Assert.That(admissions.TryArrive(bobs, out string _, out bool bobAway), Is.True);
            Assert.That((aliceAway, bobAway), Is.EqualTo((true, false)));
            Assert.That(admissions.SetAwayWhileHasSessionWaitingForCheckIn(alices, isAway: false), Is.False, "Alice's character has arrived");
        }

        /// <summary>
        /// A waiting session that ends takes the player out of the world without the character ever arriving, and a check-in that comes
        /// after that has no place to count for.
        /// </summary>
        [Test]
        public void AWaitingSessionThatEnds_LeavesWithoutArriving()
        {
            WorldAdmissions admissions = CreateAdmissions();
            CustodyToken    token      = Reserve(admissions, Alice, "Alice", Start);
            admissions.TryEnter(token, Start);

            Assert.That(admissions.EndSession(token), Is.True);

            Assert.That(admissions.NumPlayersInSession, Is.EqualTo(0));
            Assert.That(admissions.IterateOccupants(), Is.Empty);
            Assert.That(admissions.HasSessionWaitingForCheckIn(token), Is.False);
            Assert.That(admissions.HasPlaceForCustody(token), Is.False, "a check-in arriving now is turned away");
            Assert.That(admissions.TryArrive(token, out string _, out bool _), Is.False);
            Assert.That(admissions.SetAwayWhileHasSessionWaitingForCheckIn(token, isAway: true), Is.False);
        }

        // ---- The places and the world's capacity ----

        static EntityId Player(int n) => EntityId.Create(EntityKindCore.Player, (ulong)n);

        /// <summary>Returns a world with a player limit of <paramref name="playerLimit"/>, where nobody owns an allotment.</summary>
        static WorldModel WorldWithPlayerLimit(int playerLimit)
        {
            WorldModel world = TestModels.CreateWorld();
            world.PlayerLimitOverride = playerLimit;
            return world;
        }

        [Test]
        public void Reservations_CountAgainstCapacity()
        {
            WorldAdmissions admissions = CreateAdmissions();
            WorldModel      world      = WorldWithPlayerLimit(2);

            // One player is in the world, and the world reserves a place for another player on their way in, so the world is full.
            CustodyToken token = Reserve(admissions, Player(1), "One", Start);
            admissions.TryEnter(token, Start);
            Reserve(admissions, Player(2), "Two", Start);

            Assert.That(world.CanAdmit(Player(3), admissions.IterateOccupants()), Is.False);
        }

        [Test]
        public void LapsedReservations_StopCountingOnceRemoved()
        {
            WorldAdmissions admissions = CreateAdmissions();
            WorldModel      world      = WorldWithPlayerLimit(1);
            Reserve(admissions, Player(1), "One", Start);

            Assert.That(world.CanAdmit(Player(2), admissions.IterateOccupants()), Is.False);

            admissions.RemoveExpired(Start + ReservationDuration + MetaDuration.FromSeconds(1));
            Assert.That(world.CanAdmit(Player(2), admissions.IterateOccupants()), Is.True);
        }

        [Test]
        public void EndedSessions_StopCounting()
        {
            WorldAdmissions admissions = CreateAdmissions();
            WorldModel      world      = WorldWithPlayerLimit(1);
            CustodyToken    token      = Reserve(admissions, Player(1), "One", Start);
            admissions.TryEnter(token, Start);

            Assert.That(world.CanAdmit(Player(2), admissions.IterateOccupants()), Is.False);

            admissions.EndSession(token);
            Assert.That(world.CanAdmit(Player(2), admissions.IterateOccupants()), Is.True);
        }
    }
}

using Metaplay.Core;
using Metaplay.Core.Config;
using Metaplay.Core.Math;
using Metaplay.Core.Model;
using Metaplay.Core.MultiplayerEntity;
using Metaplay.Core.Serialization;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Tests of characters in a world: arriving, walking (<see cref="WorldMoveCharacter"/>), being "away", and the position rules
    /// (<see cref="PositionRules"/>).
    /// A player is away while their connection is lost or their app is paused, and their session lingers on the server.
    /// <para>
    /// Most worlds here are on the tests' own open map (<see cref="TestModels.OpenField"/>), with the shipped config but a walking
    /// speed of the tests' own.
    /// So the routes and timings that the tests check come from that map, not from the shipped layout.
    /// The test of the walking speed and the walk across a whole map use the shipped layout and config.
    /// </para>
    /// <para>
    /// The tests advance the world's time by ticking the model, as the server and the clients do.
    /// </para>
    /// </summary>
    [TestFixture]
    public class WorldMovementTests
    {
        static readonly MetaTime    T0     = MetaTime.FromMillisecondsSinceEpoch(1_700_000_000_000);
        static readonly EntityId    Alice  = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId    Bob    = EntityId.Create(EntityKindCore.Player, 2);
        static readonly EntityId    Carol  = EntityId.Create(EntityKindCore.Player, 3);

        static SharedGameConfig _gameConfig;

        [OneTimeSetUp]
        public async Task SetUp()
        {
            ConfigArchive        staticArchive = await ConfigArchive.FromFileAsync(PlayerActionTests.StaticGameConfigPath);
            ReadOnlyMemory<byte> sharedBytes   = staticArchive.GetEntryByName("Shared.mpa").Bytes;
            _gameConfig = (SharedGameConfig)GameConfigUtil.ImportSharedConfig(ConfigArchive.FromBytes(sharedBytes));
            await TestModels.LoadConfigAsync();
            _fieldConfig = TestModels.ConfigWith(global => global.WalkingSpeed = F64.FromInt(WalkingSpeed), TestModels.ParseMap("OpenField", TestModels.OpenField));
        }

        /// <summary>
        /// The walking speed of the worlds on the open field, in tiles per second.
        /// At four tiles a second, a straight step takes 250 ms and a diagonal one 350 ms, and the timings in the tests below are
        /// worked out for that.
        /// </summary>
        const int WalkingSpeed = 4;

        static SharedGameConfig _fieldConfig;

        static IntVector2 V(int x, int y) => new IntVector2(x, y);

        /// <summary>Creates a world on the open field (<see cref="TestModels.OpenField"/>), at <see cref="T0"/>.</summary>
        static WorldModel CreateWorld()
        {
            WorldModel world = new WorldModel { Name = "Fernhollow", LayoutId = _fieldConfig.MapLayouts.Keys.Single() };
            world.GameConfig = _fieldConfig;
            ((IMultiplayerModel)world).ResetTime(T0);
            return world;
        }

        /// <summary>Creates a world with the shipped layout and config, at <see cref="T0"/>.</summary>
        static WorldModel CreateShippedWorld()
        {
            WorldModel world = new WorldModel { Name = "Fernhollow", LayoutId = _gameConfig.MapLayouts.Keys.First() };
            world.GameConfig = _gameConfig;
            ((IMultiplayerModel)world).ResetTime(T0);
            return world;
        }

        static MapLayoutInfo Layout(WorldModel world) => world.Layout;

        /// <summary>
        /// Returns a move to <paramref name="destination"/>, prepared as the server prepares it: the server fills in the sender and
        /// finds the route (<see cref="WorldMoveCharacter.AugmentOnServer"/>).
        /// Asserts that the server accepts the move, but doesn't run it; <see cref="Move"/> does both.
        /// </summary>
        static WorldMoveCharacter ServerMove(WorldModel world, EntityId playerId, IntVector2 destination)
        {
            WorldMoveCharacter move = new WorldMoveCharacter(destination);
            Assert.That(move.ValidateOnServer(world, playerId), Is.True);
            return move;
        }

        static MetaActionResult Move(WorldModel world, EntityId playerId, IntVector2 destination)
            => TestModels.Execute(world, ServerMove(world, playerId, destination));

        /// <summary>
        /// Creates a world on a map of its own, drawn as one string per row: <c>.</c> is grass, <c>#</c> an obstacle and <c>S</c> the
        /// spawn point.
        /// The map has no allotments.
        /// The layout puts the merchant at (0, 0), but the merchant isn't drawn, so its tiles stay as the rows draw them.
        /// </summary>
        static WorldModel CreateWorldOnMap(params string[] rows)
        {
            string     codes = string.Concat(rows);
            int        spawnNdx = codes.IndexOf('S');
            IntVector2 spawn = V(spawnNdx % rows[0].Length, spawnNdx / rows[0].Length);
            MapLayoutInfo layout = new MapLayoutInfo(MapLayoutId.FromString("TestMap"), rows[0].Length, rows.Length, codes.Select(MapTileCodes.Decode).ToArray(),
                tileAllotments: new AllotmentId[rows[0].Length * rows.Length], merchant: V(0, 0), spawn: spawn);

            SharedGameConfig config = new SharedGameConfig();
            TestModels.SetMember(config, nameof(SharedGameConfig.MapLayouts), GameConfigLibrary<MapLayoutId, MapLayoutInfo>.CreateSolo(new List<MapLayoutInfo> { layout }));

            WorldModel world = new WorldModel { Name = "Testfield", LayoutId = layout.Id };
            world.GameConfig = config;
            ((IMultiplayerModel)world).ResetTime(T0);
            return world;
        }

        /// <summary>Ticks the world forward by <paramref name="ms"/> milliseconds, which must be a whole number of ticks.</summary>
        static void Advance(WorldModel world, int ms)
        {
            int tickMs = 1000 / world.TicksPerSecond;
            Assert.That(ms % tickMs, Is.EqualTo(0), "advance by whole ticks");
            for (int tick = 0; tick < ms / tickMs; tick++)
                world.Tick(checksumCtx: null);
        }

        static CharacterPose PoseNow(WorldModel world, EntityId playerId) => world.GetPose(world.Characters[playerId], world.CurrentTime);

        /// <summary>Puts the player's character standing on <paramref name="tile"/>, as though it had walked there.</summary>
        static WorldCharacter PlaceAt(WorldModel world, EntityId playerId, IntVector2 tile)
        {
            WorldCharacter character = new WorldCharacter(playerId, playerId.ToString(), CharacterRoute.StandingAt(tile, world.CurrentTime), Facing.South, new Outfit());
            world.Characters[playerId] = character;
            return character;
        }

        [Test]
        public void TheWalkingSpeed_ComesFromConfig()
        {
            Assert.That(CreateShippedWorld().GetWalkTiming(), Is.EqualTo(WalkTiming.FromSpeed(_gameConfig.Global.WalkingSpeed)));
            Assert.That(CreateWorld().GetWalkTiming(), Is.EqualTo(WalkTiming.FromSpeed(F64.FromInt(WalkingSpeed))), "the open field's own");
        }

        // Arriving.

        [Test]
        public void AnArrivingPlayer_StandsAtTheSpawnPoint_FacingSouth()
        {
            WorldModel world = CreateWorld();
            Advance(world, 1000);

            Assert.That(TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit())), Is.EqualTo(MetaActionResult.Success));

            WorldCharacter alice = world.Characters[Alice];
            Assert.That(alice.DisplayName, Is.EqualTo("Alice"));
            Assert.That(alice.IsAway, Is.False);
            Assert.That(alice.Route.TurningPoints, Is.EqualTo(new[] { Layout(world).Spawn }));
            Assert.That(alice.Route.StartedAt, Is.EqualTo(world.CurrentTime));
            CharacterPose pose = PoseNow(world, Alice);
            Assert.That(pose.Tile, Is.EqualTo(Layout(world).Spawn));
            Assert.That(pose.Facing, Is.EqualTo(Facing.South));
            Assert.That(pose.IsMoving, Is.False);
        }

        [Test]
        public void LaterArrivals_StandOnTheSpawnPointToo()
        {
            WorldModel world = CreateWorld();
            IntVector2 spawn = Layout(world).Spawn;
            foreach (EntityId playerId in new[] { Alice, Bob, Carol })
                TestModels.Execute(world, new WorldPlayerArrived(playerId, playerId.ToString(), new Outfit()));

            // Characters never block each other, so every arrival stands on the spawn point, whoever is already there.
            foreach (EntityId playerId in new[] { Alice, Bob, Carol })
                Assert.That(PoseNow(world, playerId).Tile, Is.EqualTo(spawn), $"{playerId}");
        }

        /// <summary>
        /// A player whose client went away while the world waited for their check-in arrives shown as away, on every copy alike.
        /// </summary>
        [Test]
        public void APlayerWhoWentAwayBeforeArriving_ArrivesAway()
        {
            WorldModel world  = CreateWorld();
            WorldModel client = TestModels.ClientCopyOf(world, _fieldConfig);

            WorldPlayerArrived arrival = new WorldPlayerArrived(Alice, "Alice", new Outfit(), isAway: true);
            Assert.That(TestModels.Execute(world, arrival), Is.EqualTo(MetaActionResult.Success));
            TestModels.Execute(client, arrival);

            Assert.That(world.Characters[Alice].IsAway, Is.True);
            Assert.That(PoseNow(world, Alice).Tile, Is.EqualTo(Layout(world).Spawn));
            Assert.That(TestModels.Checksummed(client), Is.EqualTo(TestModels.Checksummed(world)));
        }

        // Moving.

        [Test]
        public void AMove_WalksTheCharacterToTheDestination()
        {
            WorldModel world = CreateWorld();
            IntVector2 spawn = Layout(world).Spawn;
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));
            Advance(world, 500);
            MetaTime movedAt = world.CurrentTime;

            MetaActionResult result = Move(world, Alice, spawn + V(3, 0));

            Assert.That(result, Is.EqualTo(MetaActionResult.Success));
            CharacterRoute route = world.Characters[Alice].Route;
            Assert.That(route.TurningPoints, Is.EqualTo(new[] { spawn, spawn + V(3, 0) }));
            Assert.That(route.StartedAt, Is.EqualTo(movedAt), "the route starts at the world's own time");

            Advance(world, 400);
            CharacterPose walking = PoseNow(world, Alice);
            Assert.That(walking.IsMoving, Is.True);
            Assert.That(walking.Facing, Is.EqualTo(Facing.East));
            Assert.That(walking.Position.X, Is.GreaterThan(F64.FromInt(spawn.X + 1)));

            Advance(world, 400);
            CharacterPose arrived = PoseNow(world, Alice);
            Assert.That(arrived.IsMoving, Is.False);
            Assert.That(arrived.Tile, Is.EqualTo(spawn + V(3, 0)));
            Assert.That(arrived.Facing, Is.EqualTo(Facing.East));
        }

        [Test]
        public void AMove_TheServerFillsInTheSender_SoAClientMovesOnlyItsOwnCharacter()
        {
            WorldModel world = CreateWorld();
            IntVector2 spawn = Layout(world).Spawn;
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));
            TestModels.Execute(world, new WorldPlayerArrived(Bob, "Bob", new Outfit()));
            IntVector2 bobStart = PoseNow(world, Bob).Tile;

            WorldMoveCharacter move = new WorldMoveCharacter(spawn + V(0, 2));
            TestModels.SetMember(move, nameof(WorldMoveCharacter.PlayerId), Bob);
            Assert.That(move.ValidateOnServer(world, Alice), Is.True);

            Assert.That(move.PlayerId, Is.EqualTo(Alice), "whatever the client put there");
            Assert.That(TestModels.Execute(world, move), Is.EqualTo(MetaActionResult.Success));
            Assert.That(world.Characters[Alice].Route.TurningPoints[^1], Is.EqualTo(spawn + V(0, 2)));
            Assert.That(world.Characters[Bob].Route.TurningPoints, Is.EqualTo(new[] { bobStart }));
        }

        [Test]
        public void AMove_ReachesClientsWithItsSenderAndRoute_AndRunsTheSameThere()
        {
            WorldModel world = CreateWorld();
            IntVector2 spawn = Layout(world).Spawn;
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));
            WorldModel client = SendToClient(world);

            WorldMoveCharacter move     = ServerMove(world, Alice, spawn + V(-3, -2));
            byte[]             sent     = MetaSerialization.SerializeTagged<ModelAction>(move, MetaSerializationFlags.SendOverNetwork, logicVersion: null);
            WorldMoveCharacter received = (WorldMoveCharacter)MetaSerialization.DeserializeTagged<ModelAction>(sent, MetaSerializationFlags.SendOverNetwork, resolver: null, logicVersion: null);

            Assert.That(received.PlayerId, Is.EqualTo(Alice));
            Assert.That(received.Destination, Is.EqualTo(spawn + V(-3, -2)));
            Assert.That(received.SearchOutcome, Is.EqualTo(RouteOutcome.Found));
            Assert.That(received.TurningPoints, Is.EqualTo(move.TurningPoints));

            Assert.That(TestModels.Execute(world, move), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(client, received), Is.EqualTo(MetaActionResult.Success));
            Assert.That(client.Characters[Alice].Route.TurningPoints, Is.EqualTo(world.Characters[Alice].Route.TurningPoints));
            Assert.That(client.Characters[Alice].Route.StartedAt, Is.EqualTo(world.Characters[Alice].Route.StartedAt));
        }

        /// <summary>Returns a copy of the world as a client that joins now receives it.</summary>
        static WorldModel SendToClient(WorldModel world)
        {
            byte[]     sent     = MetaSerialization.SerializeTagged(world, MetaSerializationFlags.SendOverNetwork, logicVersion: null);
            WorldModel received = MetaSerialization.DeserializeTagged<WorldModel>(sent, MetaSerializationFlags.SendOverNetwork, resolver: null, logicVersion: null);
            received.GameConfig = world.GameConfig;
            return received;
        }

        [Test]
        public void AClientJoiningMidWalk_SeesTheCharacterWhereTheServerDoes()
        {
            WorldModel world = CreateWorld();
            IntVector2 spawn = Layout(world).Spawn;
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));
            Advance(world, 700);
            Move(world, Alice, spawn + V(4, 4));
            Advance(world, 300);

            WorldModel client = SendToClient(world);

            Assert.That(client.CurrentTime, Is.EqualTo(world.CurrentTime));
            Assert.That(client.Characters[Alice].Route.StartedAt, Is.EqualTo(world.Characters[Alice].Route.StartedAt));
            Assert.That(client.Characters[Alice].Route.TurningPoints, Is.EqualTo(world.Characters[Alice].Route.TurningPoints));
            CharacterPose serverPose = PoseNow(world, Alice);
            CharacterPose clientPose = PoseNow(client, Alice);
            Assert.That(serverPose.StepFrom, Is.Not.EqualTo(serverPose.StepTo), "the test catches Alice between tiles");
            Assert.That(clientPose.Position, Is.EqualTo(serverPose.Position));
            Assert.That(clientPose.StepTo, Is.EqualTo(serverPose.StepTo));
            Assert.That(clientPose.Facing, Is.EqualTo(serverPose.Facing));

            // The server and the client carry on in step: the next tick, and a move made after it, give the same result on both.
            Advance(world, 100);
            Advance(client, 100);
            WorldMoveCharacter move = ServerMove(world, Alice, spawn + V(-2, 0));
            Assert.That(TestModels.Execute(world, move), Is.EqualTo(MetaActionResult.Success));
            Assert.That(TestModels.Execute(client, move), Is.EqualTo(MetaActionResult.Success));
            Assert.That(client.Characters[Alice].Route.TurningPoints, Is.EqualTo(world.Characters[Alice].Route.TurningPoints));
            Assert.That(client.Characters[Alice].Route.StartedAt, Is.EqualTo(world.Characters[Alice].Route.StartedAt));
            Assert.That(PoseNow(client, Alice).Position, Is.EqualTo(PoseNow(world, Alice).Position));
        }

        [Test]
        public void AMove_ToAnEnclosedTile_IsRefusedAsUnreachable()
        {
            WorldModel world = CreateWorldOnMap(
                "S......",
                "....###",
                "....#.#",
                "....###");
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));

            Assert.That(Move(world, Alice, V(5, 2)), Is.EqualTo(ActionResults.MoveDestinationUnreachable));
            Assert.That(world.Characters[Alice].Route.TurningPoints, Is.EqualTo(new[] { V(0, 0) }));
        }

        [Test]
        public void AMove_WhoseSearchWouldCostTooMuch_IsRefusedAsTooFar()
        {
            // An open map with more tiles than the search cap, where the destination is walled off.
            // Finding that out would mean searching every tile, so the search gives up instead.
            string[] rows = new string[100];
            for (int y = 0; y < rows.Length; y++)
                rows[y] = new string('.', 150);
            rows[0] = "S" + rows[0].Substring(1);
            rows[96] = new string('.', 146) + "###.";
            rows[97] = new string('.', 146) + "#.#.";
            rows[98] = new string('.', 146) + "###.";
            WorldModel world = CreateWorldOnMap(rows);
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));

            Assert.That(Move(world, Alice, V(147, 97)), Is.EqualTo(ActionResults.MoveDestinationTooFar));
            Assert.That(Move(world, Alice, V(149, 99)), Is.EqualTo(MetaActionResult.Success), "a reachable tile as far away is found");
        }

        [Test]
        public void AMove_ToABlockedTile_OrOffTheMap_IsRefused_AndChangesNothing()
        {
            WorldModel world  = CreateWorld();
            MapLayoutInfo layout = Layout(world);
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));
            Move(world, Alice, layout.Spawn + V(3, 0));
            Advance(world, 300);
            CharacterRoute before = world.Characters[Alice].Route;

            Assert.That(layout.IsWalkable(V(0, 0)), Is.False, "the map's edge is an obstacle");
            Assert.That(Move(world, Alice, V(0, 0)), Is.EqualTo(ActionResults.MoveDestinationBlocked));
            Assert.That(Move(world, Alice, layout.Merchant), Is.EqualTo(ActionResults.MoveDestinationBlocked));
            Assert.That(Move(world, Alice, V(-1, 10)), Is.EqualTo(ActionResults.MoveDestinationOutsideMap));
            Assert.That(Move(world, Alice, V(layout.Width, 10)), Is.EqualTo(ActionResults.MoveDestinationOutsideMap));
            Assert.That(Move(world, Alice, V(10, layout.Height)), Is.EqualTo(ActionResults.MoveDestinationOutsideMap));

            Assert.That(world.Characters[Alice].Route, Is.SameAs(before));
        }

        sealed class RecordingListener : IWorldModelClientListener
        {
            public readonly List<(EntityId PlayerId, IntVector2 Destination, MetaActionResult Result)> Refused = new List<(EntityId, IntVector2, MetaActionResult)>();

            public void OnMoveRefused(EntityId playerId, IntVector2 destination, MetaActionResult result) => Refused.Add((playerId, destination, result));
        }

        [Test]
        public void ARefusedMove_TellsTheClientListener_WhereItWasTo_AndAnAcceptedOneDoesNot()
        {
            WorldModel world = CreateWorld();
            MapLayoutInfo layout = Layout(world);
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));
            WorldModel        client   = SendToClient(world);
            RecordingListener listener = new RecordingListener();
            client.ClientListener = listener;

            // The server sends a refused move back to its sender as it ran on the server, with what the server filled in.
            WorldMoveCharacter refused = ServerMove(world, Alice, layout.Merchant);
            Assert.That(TestModels.Execute(client, refused), Is.EqualTo(ActionResults.MoveDestinationBlocked));
            WorldMoveCharacter accepted = ServerMove(world, Alice, layout.Spawn + V(2, 0));
            Assert.That(TestModels.Execute(client, accepted), Is.EqualTo(MetaActionResult.Success));

            Assert.That(listener.Refused, Is.EqualTo(new[] { (Alice, layout.Merchant, ActionResults.MoveDestinationBlocked) }));
        }

        [Test]
        public void ADryRunOfARefusedMove_DoesNotTellTheClientListener()
        {
            WorldModel world = CreateWorld();
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));
            RecordingListener listener = new RecordingListener();
            world.ClientListener = listener;

            WorldMoveCharacter refused = ServerMove(world, Alice, Layout(world).Merchant);

            Assert.That(refused.InvokeExecute(world, commit: false), Is.EqualTo(ActionResults.MoveDestinationBlocked));
            Assert.That(listener.Refused, Is.Empty);
        }

        [Test]
        public void TheClientListener_IsCarriedToANewCopyOfTheModel()
        {
            WorldModel world = CreateWorld();
            RecordingListener listener = new RecordingListener();
            world.ClientListener = listener;
            WorldModel copy = SendToClient(world);
            Assert.That(copy.ClientListener, Is.SameAs(EmptyWorldModelClientListener.Instance));

            world.GetRuntimeData().CopySideEffectListenersTo(copy);

            Assert.That(copy.ClientListener, Is.SameAs(listener));
        }

        [Test]
        public void AMoveMidWalk_FinishesTheCurrentStep_ThenFollowsTheNewRoute()
        {
            WorldModel world = CreateWorld();
            IntVector2 spawn = Layout(world).Spawn;
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));
            Move(world, Alice, spawn + V(4, 0));

            // After 300 ms, at 250 ms a step, Alice is 50 ms into her second step.
            Advance(world, 300);
            CharacterPose before = PoseNow(world, Alice);
            Assert.That(before.StepFrom, Is.EqualTo(spawn + V(1, 0)));
            Assert.That(before.StepTo, Is.EqualTo(spawn + V(2, 0)));

            IntVector2 destination = spawn + V(2, -3);
            Assert.That(Move(world, Alice, destination), Is.EqualTo(MetaActionResult.Success));

            CharacterRoute route = world.Characters[Alice].Route;
            Assert.That(route.TurningPoints[0], Is.EqualTo(spawn + V(1, 0)), "the new route starts with the step being taken");
            Assert.That(route.TurningPoints[1], Is.EqualTo(spawn + V(2, 0)), "and turns where that step ends");
            Assert.That(route.TurningPoints[^1], Is.EqualTo(destination), "and ends at the destination");
            Assert.That(route.StartedAt, Is.EqualTo(world.CurrentTime - MetaDuration.FromMilliseconds(50)));

            CharacterPose after = PoseNow(world, Alice);
            Assert.That(after.Position, Is.EqualTo(before.Position), "the character doesn't jump");
            Assert.That(after.StepTo, Is.EqualTo(before.StepTo));

            Advance(world, 1000);
            Assert.That(PoseNow(world, Alice).Tile, Is.EqualTo(destination));
            Assert.That(PoseNow(world, Alice).IsMoving, Is.False);
            Assert.That(PoseNow(world, Alice).Facing, Is.EqualTo(Facing.North));
        }

        [Test]
        public void AMoveMidWalk_ToTheTileBeingSteppedOnto_StopsThere()
        {
            WorldModel world = CreateWorld();
            IntVector2 spawn = Layout(world).Spawn;
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));
            Move(world, Alice, spawn + V(0, 4));
            Advance(world, 100);

            Assert.That(Move(world, Alice, spawn + V(0, 1)), Is.EqualTo(MetaActionResult.Success));

            Assert.That(world.Characters[Alice].Route.TurningPoints, Is.EqualTo(new[] { spawn, spawn + V(0, 1) }));
            Advance(world, 1000);
            Assert.That(PoseNow(world, Alice).Tile, Is.EqualTo(spawn + V(0, 1)));
            Assert.That(PoseNow(world, Alice).Facing, Is.EqualTo(Facing.South));
        }

        [Test]
        public void AMoveMidStep_BackToWhereTheStepStarted_FinishesTheStepAndTurnsBack()
        {
            WorldModel world = CreateWorld();
            IntVector2 spawn = Layout(world).Spawn;
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));
            Move(world, Alice, spawn + V(0, 3));
            Advance(world, 100);
            CharacterPose before = PoseNow(world, Alice);

            Assert.That(Move(world, Alice, spawn), Is.EqualTo(MetaActionResult.Success));

            Assert.That(world.Characters[Alice].Route.TurningPoints, Is.EqualTo(new[] { spawn, spawn + V(0, 1), spawn }));
            Assert.That(PoseNow(world, Alice).Position, Is.EqualTo(before.Position));
            Advance(world, 200);
            Assert.That(PoseNow(world, Alice).Facing, Is.EqualTo(Facing.North), "on the way back");
            Advance(world, 200);
            Assert.That(PoseNow(world, Alice).Tile, Is.EqualTo(spawn));
            Assert.That(PoseNow(world, Alice).IsMoving, Is.False);
        }

        [Test]
        public void SeveralMovesWithinOneStep_EachCarryOnFromTheSameStep()
        {
            WorldModel world = CreateWorld();
            IntVector2 spawn = Layout(world).Spawn;
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));
            Move(world, Alice, spawn + V(0, 3));
            Advance(world, 100);
            CharacterPose pending = PoseNow(world, Alice);

            // Alice makes two moves at the same moment, and a third one a tick later, all within the first step.
            Assert.That(Move(world, Alice, spawn + V(3, 1)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(Move(world, Alice, spawn + V(-3, 1)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(PoseNow(world, Alice).Position, Is.EqualTo(pending.Position));
            Advance(world, 100);
            CharacterPose later = PoseNow(world, Alice);
            Assert.That(later.StepFrom, Is.EqualTo(spawn));
            Assert.That(later.StepTo, Is.EqualTo(spawn + V(0, 1)));
            Assert.That(Move(world, Alice, spawn + V(0, 2)), Is.EqualTo(MetaActionResult.Success));

            CharacterRoute route = world.Characters[Alice].Route;
            Assert.That(route.TurningPoints, Is.EqualTo(new[] { spawn, spawn + V(0, 2) }));
            Assert.That(route.StartedAt, Is.EqualTo(T0), "still the first step's start");
            Assert.That(PoseNow(world, Alice).Position, Is.EqualTo(later.Position));
            Advance(world, 500);
            Assert.That(PoseNow(world, Alice).Tile, Is.EqualTo(spawn + V(0, 2)));
        }

        [Test]
        public void AMove_ToWhereTheCharacterStands_KeepsItsFacing()
        {
            WorldModel world = CreateWorld();
            IntVector2 spawn = Layout(world).Spawn;
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));
            Move(world, Alice, spawn + V(-2, 0));
            Advance(world, 1000);

            Assert.That(Move(world, Alice, spawn + V(-2, 0)), Is.EqualTo(MetaActionResult.Success));

            Assert.That(world.Characters[Alice].Route.TurningPoints, Is.EqualTo(new[] { spawn + V(-2, 0) }));
            Assert.That(PoseNow(world, Alice).Facing, Is.EqualTo(Facing.West));
        }

        [Test]
        public void AMove_AcrossTheWholeMap_IsFound()
        {
            WorldModel    world  = CreateShippedWorld();
            MapLayoutInfo layout = Layout(world);
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));

            // Alice walks to the allotment tile furthest towards the top-right of the map, which is far from the spawn point.
            IntVector2 destination = layout.GetAllotmentTiles(layout.AllotmentIds[0])[0];
            foreach (AllotmentId allotmentId in layout.AllotmentIds)
            {
                foreach (IntVector2 tile in layout.GetAllotmentTiles(allotmentId))
                {
                    if (tile.X - tile.Y > destination.X - destination.Y)
                        destination = tile;
                }
            }

            Assert.That(Move(world, Alice, destination), Is.EqualTo(MetaActionResult.Success));
            Advance(world, (int)TestModels.RouteDuration(world.Characters[Alice].Route, world.GetWalkTiming()).Milliseconds / 100 * 100 + 100);
            Assert.That(PoseNow(world, Alice).Tile, Is.EqualTo(destination));
        }

        // Away.

        [Test]
        public void APlayer_CanBeMarkedAway_AndBack()
        {
            WorldModel world = CreateWorld();
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));

            Assert.That(TestModels.Execute(world, new WorldPlayerAway(Alice, isAway: true)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(world.Characters[Alice].IsAway, Is.True);

            Assert.That(TestModels.Execute(world, new WorldPlayerAway(Alice, isAway: false)), Is.EqualTo(MetaActionResult.Success));
            Assert.That(world.Characters[Alice].IsAway, Is.False);
        }

        [Test]
        public void MarkingAway_APlayerNotInTheWorld_IsRefused()
        {
            WorldModel world = CreateWorld();

            Assert.That(TestModels.Execute(world, new WorldPlayerAway(Alice, isAway: true)), Is.EqualTo(ActionResults.PlayerNotInWorld));
        }

        [Test]
        public void TheAwayFlag_ReachesClients()
        {
            WorldModel world = CreateWorld();
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));
            TestModels.Execute(world, new WorldPlayerAway(Alice, isAway: true));

            byte[]     sent     = MetaSerialization.SerializeTagged(world, MetaSerializationFlags.SendOverNetwork, logicVersion: null);
            WorldModel received = MetaSerialization.DeserializeTagged<WorldModel>(sent, MetaSerializationFlags.SendOverNetwork, resolver: null, logicVersion: null);

            Assert.That(received.Characters[Alice].IsAway, Is.True);
            Assert.That(received.Characters[Alice].Route.TurningPoints, Is.EqualTo(world.Characters[Alice].Route.TurningPoints));
        }

        // Position rules.

        [Test]
        public void TheTileACharacterIsOn_FollowsItsWalk()
        {
            WorldModel world = CreateWorld();
            IntVector2 spawn = Layout(world).Spawn;
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));
            WorldCharacter alice = world.Characters[Alice];
            Move(world, Alice, spawn + V(0, 3));

            Assert.That(PositionRules.TileOf(world, alice, world.CurrentTime), Is.EqualTo(spawn));
            Assert.That(PositionRules.TileOf(world, alice, world.CurrentTime + MetaDuration.FromMilliseconds(100)), Is.EqualTo(spawn));
            Assert.That(PositionRules.TileOf(world, alice, world.CurrentTime + MetaDuration.FromMilliseconds(200)), Is.EqualTo(spawn + V(0, 1)));
            Assert.That(PositionRules.TileOf(world, alice, world.CurrentTime + MetaDuration.FromMilliseconds(5000)), Is.EqualTo(spawn + V(0, 3)));
        }

        [Test]
        public void TradingReach_IsTheSameOrANeighbouringTile_DiagonalsIncluded()
        {
            WorldModel     world = CreateWorld();
            IntVector2     spawn = Layout(world).Spawn;
            WorldCharacter alice = PlaceAt(world, Alice, spawn);
            MetaTime       now   = world.CurrentTime;

            foreach (IntVector2 offset in new[] { V(0, 0), V(1, 0), V(1, 1), V(-1, -1), V(0, -1) })
                Assert.That(PositionRules.IsWithinTradingReach(world, alice, PlaceAt(world, Bob, spawn + offset), now), Is.True, $"Bob at {offset}");
            foreach (IntVector2 offset in new[] { V(2, 0), V(2, 2), V(0, -2), V(-2, 1) })
                Assert.That(PositionRules.IsWithinTradingReach(world, alice, PlaceAt(world, Bob, spawn + offset), now), Is.False, $"Bob at {offset}");

            // The rule is only about where the two characters are, so a character is within reach of itself.
            // Trading with oneself is refused by the trade's own checks (TradeResults.CannotTradeWithSelf).
            Assert.That(PositionRules.IsWithinTradingReach(world, alice, alice, now), Is.True, "with oneself");
        }

        [Test]
        public void TradingReach_FollowsWalkingCharacters()
        {
            WorldModel     world = CreateWorld();
            IntVector2     spawn = Layout(world).Spawn;
            TestModels.Execute(world, new WorldPlayerArrived(Alice, "Alice", new Outfit()));
            WorldCharacter bob   = PlaceAt(world, Bob, spawn + V(4, 0));
            Move(world, Alice, spawn + V(3, 0));

            Assert.That(PositionRules.IsWithinTradingReach(world, world.Characters[Alice], bob, world.CurrentTime), Is.False);
            Advance(world, 1000);
            Assert.That(PositionRules.IsWithinTradingReach(world, world.Characters[Alice], bob, world.CurrentTime), Is.True);
        }

        /// <summary>
        /// A character is "at the merchant" on a tile next to any tile of the merchant's footprint, diagonals included.
        /// On the open field, that is every tile of the ring around the footprint, which is grass, and none of the tiles in the ring
        /// around that.
        /// </summary>
        [Test]
        public void NearTheMerchant_IsOnATileNextToAnyOfItsTiles()
        {
            WorldModel world = CreateWorld();
            IntVector2 corner = Layout(world).Merchant;
            int        size   = MapLayoutInfo.MerchantSize;
            MetaTime   now    = world.CurrentTime;

            int numBeside = 0;
            for (int dy = -2; dy <= size + 1; dy++)
            {
                for (int dx = -2; dx <= size + 1; dx++)
                {
                    bool onIt   = dx >= 0 && dx < size && dy >= 0 && dy < size;
                    bool beside = !onIt && dx >= -1 && dx <= size && dy >= -1 && dy <= size;
                    if (onIt)
                    {
                        Assert.That(Layout(world).IsWalkable(corner + V(dx, dy)), Is.False, $"the merchant's own tile at {V(dx, dy)}");
                        continue;
                    }
                    Assert.That(PositionRules.IsNearMerchant(world, PlaceAt(world, Alice, corner + V(dx, dy)), now), Is.EqualTo(beside), $"at {V(dx, dy)}");
                    if (beside)
                        numBeside++;
                }
            }
            Assert.That(numBeside, Is.EqualTo(4 * size + 4), "the ring around the footprint");
        }
    }
}

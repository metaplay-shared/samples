using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game.ClientCore;
using Game.Logic;
using Metaplay.Core;
using Metaplay.Core.Model;
using Metaplay.Core.MultiplayerEntity;
using Metaplay.Core.Serialization;

namespace Game.MatchScript
{
    /// <summary>
    /// Plays a scripted match without a server and records it as a <see cref="MatchRecording"/>, which the clients play
    /// back to capture videos of the same match (<see cref="MatchReplay"/>). Three players and one CPU nation sit on
    /// four neighbouring blocs, so that the camera the recording names sees all their cities and the missiles between
    /// them. The match's own ticks play the CPU nation, as on the server. A script plays the three players
    /// (<see cref="RunPlayer"/>).
    ///
    /// Every choice comes from fixed seeds, so the tool writes the same file on every run. Run from the sample's root
    /// whenever the match rules change:
    /// <code>dotnet run --project tools/MatchScript</code>
    /// </summary>
    public static class MatchScriptTool
    {
        const string DefaultOutputPath = "ClientAssets/Replays/showcase.bin";
        const string WorldPath         = "ClientAssets/Globe/world.bin";

        /// <summary>
        /// Each seat's nation name and the bloc it plays on. The first <see cref="PlayerSeats"/> seats are players.
        /// Each player is named after the client whose capture script shows that seat by default.
        /// </summary>
        static readonly (string Name, string Bloc)[] Seats =
        {
            ("Web",   "EURO"),
            ("Godot", "SOUTHAM"),
            ("Unity", "AFRIKA"),
            ("CPU 1", "NORAM"),
        };
        const int PlayerSeats = 3;

        /// <summary>Where the camera faces: over the Atlantic, between the four blocs.</summary>
        const float CameraLatitude  = 18f;
        const float CameraLongitude = -38f;

        /// <summary>
        /// The recording stops <see cref="MaxRoundTicks"/> into the round, or <see cref="ResultTicks"/> after the
        /// round ends when the round ends sooner.
        /// </summary>
        const int MaxRoundTicks = 40 * MatchModel.TicksPerSecondConst;
        const int ResultTicks   = 4 * MatchModel.TicksPerSecondConst;

        /// <summary>
        /// A launch a player has planned. The warhead shows armed from <see cref="ArmTick"/> until the launch at
        /// <see cref="LaunchTick"/>.
        /// </summary>
        sealed class PlannedLaunch
        {
            public WarheadType Warhead;
            public long        ArmTick;
            public long        LaunchTick;
        }

        sealed class ScriptedPlayer
        {
            public EntityId      Id;
            public PlannedLaunch Plan;
            public long          LastLaunchTick = long.MinValue / 2;
        }

        public static int Main(string[] args)
        {
            string outputPath = args.Length > 0 ? args[0] : DefaultOutputPath;
            if (!Directory.Exists("tools/MatchScript"))
            {
                Console.Error.WriteLine("Run from the sample's root: dotnet run --project tools/MatchScript");
                return 1;
            }

            MetaplayCore.InitializeForExternalApp("MatchScript");

            WorldTopology topology = WorldData.Deserialize(File.ReadAllBytes(WorldPath)).CreateTopology();
            MatchRecording recording = Record(topology);
            byte[] bytes = recording.Serialize();
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath)));
            File.WriteAllBytes(outputPath, bytes);

            PrintSummary(recording, outputPath, bytes.Length);
            return 0;
        }

        public static MatchRecording Record(WorldTopology topology)
        {
            EntityId[] nationIds = Seats
                .Select((seat, ndx) => ndx < PlayerSeats
                    ? EntityId.Create(EntityKindCore.Player, (ulong)(ndx + 1))
                    : EntityId.Create(EntityKindGame.CpuNation, (ulong)(ndx + 1)))
                .ToArray();

            MatchModel match = CreateMatch(topology, nationIds);
            MatchModel initialModel = MetaSerialization.CloneTagged(match, MetaSerializationFlags.IncludeAll, logicVersion: null, resolver: null);

            RandomPCG rng = RandomPCG.CreateFromSeed(7);
            List<ScriptedPlayer> players = nationIds.Take(PlayerSeats).Select(id => new ScriptedPlayer { Id = id }).ToList();
            List<MatchRecordingAction> actions = new List<MatchRecordingAction>();
            int nextAction = 0;
            long endTick = MatchModel.StartDelayTicks + MaxRoundTicks;
            while (match.CurrentTick < endTick)
            {
                MatchRecording.RunTick(match, actions, ref nextAction);
                if (match.Phase == MatchPhase.Ended)
                {
                    endTick = Math.Min(endTick, match.CurrentTick + ResultTicks);
                    continue;
                }
                if (match.Phase != MatchPhase.Active)
                    continue;

                foreach (ScriptedPlayer player in players)
                {
                    MatchRecordingAction launch = RunPlayer(match, player, rng);
                    if (launch == null)
                        continue;
                    // Executes the launch as MatchRecording.RunTick executes a recorded action, and steps
                    // nextAction past it so that RunTick does not execute it again.
                    actions.Add(launch);
                    launch.Action.InvokeExecute(match, commit: true);
                    nextAction++;
                }
            }

            return new MatchRecording(initialModel, actions, endTick, CameraLatitude, CameraLongitude);
        }

        /// <summary>
        /// Creates the match in its briefing. The cities' populations are split by a fixed seed. The match id is the
        /// first one whose globe layout (<see cref="MatchGlobeLayout"/>) puts each seat on its bloc.
        /// </summary>
        static MatchModel CreateMatch(WorldTopology topology, EntityId[] nationIds)
        {
            RandomPCG populationRng = RandomPCG.CreateFromSeed(3);
            MatchModel match = new MatchModel();
            ((IMultiplayerModel)match).ResetTime(MetaTime.FromDateTime(new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc)));
            for (int seat = 0; seat < Seats.Length; seat++)
            {
                match.AddNation(nationIds[seat], new MatchNationState(Seats[seat].Name,
                    MatchModel.SplitPopulationRandomly(MatchModel.TotalPopulationPerNation, MatchModel.CitiesPerNation, populationRng)));
            }

            for (ulong value = 1; value < 1_000_000; value++)
            {
                match.EntityId = EntityId.Create(EntityKindGame.Match, value);
                MatchGlobeLayout layout = MatchGlobeLayout.Build(match, topology);
                if (Enumerable.Range(0, Seats.Length).All(seat => layout.GetBlocName(nationIds[seat]) == Seats[seat].Bloc))
                    return match;
            }
            throw new InvalidOperationException("No match id puts the seats on their blocs");
        }

        /// <summary>
        /// Runs one tick of a scripted player. Plans the next launch when a warhead is ready, and returns the launch
        /// when its tick has come, or null. A player arms one warhead at a time, about a second before firing it. A
        /// player fires at the enemy city closest to falling, which shortens the round.
        /// </summary>
        static MatchRecordingAction RunPlayer(MatchModel match, ScriptedPlayer player, RandomPCG rng)
        {
            MatchNationState self = match.Nations[player.Id];
            if (self.IsEliminated)
                return null;

            long tick = match.CurrentTick;
            if (player.Plan == null)
            {
                if (self.ReadyWarheads.Count == 0)
                    return null;
                // The biggest ready warhead, armed after a moment to react and fired after a moment to aim.
                WarheadType warhead = self.ReadyWarheads.Max();
                long armTick = Math.Max(tick + rng.NextIntMinMax(3, 12), player.LastLaunchTick + 4);
                player.Plan = new PlannedLaunch { Warhead = warhead, ArmTick = armTick, LaunchTick = armTick + rng.NextIntMinMax(7, 13) };
                return null;
            }

            if (tick < player.Plan.LaunchTick)
                return null;

            WarheadType planned = player.Plan.Warhead;
            long plannedArmTick = player.Plan.ArmTick;
            player.Plan = null;
            if (!TryPickTarget(match, player.Id, rng, out EntityId targetNation, out int targetCity))
                return null;

            MatchLaunchMissile launch = new MatchLaunchMissile(planned, targetNation, targetCity);
            launch.ValidateOnServer(player.Id);
            if (!launch.InvokeExecute(match, commit: false).IsSuccess)
                return null;
            player.LastLaunchTick = tick;
            return new MatchRecordingAction(tick, launch, plannedArmTick);
        }

        /// <summary>
        /// Picks the enemy city that will have the least population left after the missiles already flying to it
        /// land, among the cities those missiles do not destroy. Picks a random standing enemy city when those missiles
        /// destroy every one. Returns false when no enemy city stands.
        /// </summary>
        static bool TryPickTarget(MatchModel match, EntityId selfId, RandomPCG rng, out EntityId targetNation, out int targetCity)
        {
            targetNation = EntityId.None;
            targetCity   = -1;
            int bestRemaining = int.MaxValue;
            List<(EntityId Nation, int City)> alive = new List<(EntityId, int)>();
            foreach ((EntityId nationId, MatchNationState nation) in match.Nations)
            {
                if (nationId == selfId || nation.IsEliminated)
                    continue;
                for (int city = 0; city < nation.Cities.Count; city++)
                {
                    if (nation.Cities[city].IsDestroyed)
                        continue;
                    alive.Add((nationId, city));
                    int incoming = match.Missiles
                        .Where(missile => missile.TargetNation == nationId && missile.TargetCityIndex == city)
                        .Sum(missile => MatchModel.GetWarheadSpec(missile.Warhead).Megatons);
                    int remaining = nation.Cities[city].Population - incoming;
                    if (remaining > 0 && remaining < bestRemaining)
                    {
                        bestRemaining = remaining;
                        targetNation  = nationId;
                        targetCity    = city;
                    }
                }
            }

            if (targetCity < 0 && alive.Count > 0)
                (targetNation, targetCity) = rng.Choice(alive);
            return targetCity >= 0;
        }

        static void PrintSummary(MatchRecording recording, string outputPath, int size)
        {
            MatchReplay replay = new MatchReplay(recording, new EmptyMatchModelClientListener());
            replay.SeekToTick(recording.EndTick);
            MatchModel match = replay.Model;

            Console.WriteLine($"Recorded match -> {outputPath} ({size} bytes)");
            Console.WriteLine($"  player launches: {recording.Actions.Count}");
            Console.WriteLine($"  end:             tick {recording.EndTick} ({recording.EndTick / (double)MatchModel.TicksPerSecondConst:0.0} s, {replay.FrameCount} frames at {MatchReplay.FramesPerSecond} fps)");
            Console.WriteLine($"  phase at end:    {match.Phase}, winner {(match.Winner == EntityId.None ? "none" : match.Nations[match.Winner].Name)}");
            foreach ((EntityId nationId, MatchNationState nation) in match.Nations)
                Console.WriteLine($"  {nation.Name,-6} launched {nation.LaunchCount,3}, population {nation.TotalPopulation,3}{(nation.IsEliminated ? " (eliminated)" : "")}");
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using Metaplay.Core;
using Metaplay.Core.Model;
using Metaplay.Core.MultiplayerEntity;
using Metaplay.Core.Serialization;
using NUnit.Framework;

namespace Game.Logic.Tests
{
    [TestFixture]
    public class MatchModelTests
    {
        #region Helpers

        static MatchModel CreateMatch(int roundEndTick, params EntityId[] nationIds) => TestModels.CreateActiveMatch(roundEndTick, nationIds);

        static EntityId NewPlayer() => EntityId.CreateRandom(EntityKindCore.Player);

        static EntityId NewCpu() => EntityId.CreateRandom(EntityKindGame.CpuNation);

        static void Tick(MatchModel model, int numTicks) => TestModels.Tick(model, numTicks);

        static MetaActionResult Launch(MatchModel model, EntityId issuer, WarheadType warhead, EntityId target, int cityIndex)
        {
            MatchLaunchMissile action = new MatchLaunchMissile(warhead, target, cityIndex);
            action.ValidateOnServer(issuer);
            return action.InvokeExecute(model, commit: true);
        }

        #endregion

        [Test]
        public void StartingPhaseHoldsThenBeginsTheRound()
        {
            EntityId a = NewPlayer();
            EntityId b = NewPlayer();
            MatchModel match = CreateMatch(roundEndTick: 0, a, b);
            match.Phase = MatchPhase.Starting;   // CreateMatch returns a match in the Active phase.

            Tick(match, MatchModel.StartDelayTicks - 1);
            Assert.That(match.Phase, Is.EqualTo(MatchPhase.Starting));

            Tick(match, 1);
            Assert.That(match.Phase, Is.EqualTo(MatchPhase.Active));
            Assert.That(match.RoundEndTick, Is.EqualTo(MatchModel.StartDelayTicks + MatchModel.RoundDurationTicks));
        }

        [Test]
        public void WarheadsChargeInParallelOnTheirOwnTimers()
        {
            EntityId nation = NewPlayer();
            EntityId other = NewPlayer();
            MatchModel match = CreateMatch(roundEndTick: 100000, nation, other);
            Assert.That(match.Nations[nation].ReadyWarheads, Is.Empty);

            Tick(match, MatchModel.GetWarheadSpec(WarheadType.Mt10).ChargeTicks + 1);
            Assert.That(match.Nations[nation].HasReady(WarheadType.Mt10), Is.True);
            Assert.That(match.Nations[nation].IsCharging(WarheadType.Mt100), Is.True);

            int slowest = MatchModel.WarheadTypes.Max(type => MatchModel.GetWarheadSpec(type).ChargeTicks);
            Tick(match, slowest);
            Assert.That(match.Nations[nation].ReadyWarheads, Is.EquivalentTo(MatchModel.WarheadTypes));
        }

        [Test]
        public void LaunchedWarheadStartsChargingAgain()
        {
            EntityId attacker = NewPlayer();
            EntityId target = NewPlayer();
            MatchModel match = CreateMatch(roundEndTick: 100000, attacker, target);

            WarheadType warhead = WarheadType.Mt10;

            Tick(match, MatchModel.GetWarheadSpec(warhead).ChargeTicks + 1);
            Assert.That(match.Nations[attacker].HasReady(warhead), Is.True);
            Assert.That(Launch(match, attacker, warhead, target, cityIndex: 0).IsSuccess, Is.True);
            Assert.That(match.Nations[attacker].HasReady(warhead), Is.False);

            // The charge starts on the tick after the launch.
            Tick(match, 1);
            Assert.That(match.Nations[attacker].IsCharging(warhead), Is.True);
            Tick(match, MatchModel.GetWarheadSpec(warhead).ChargeTicks + 1);
            Assert.That(match.Nations[attacker].HasReady(warhead), Is.True);
        }

        [Test]
        public void MissileIdsAreUniqueOverAWholeRound()
        {
            EntityId[] nations = { NewCpu(), NewCpu(), NewCpu(), NewCpu() };
            MatchModel match = CreateMatch(roundEndTick: MatchModel.RoundDurationTicks, nations);
            foreach (CityState city in match.Nations.Values.SelectMany(nation => nation.Cities))
                city.Population = 1_000_000; // nobody is eliminated, so everyone fires all round

            HashSet<InFlightMissile> seen = new HashSet<InFlightMissile>(ReferenceEqualityComparer.Instance);
            List<int> ids = new List<int>();
            while (match.Phase == MatchPhase.Active)
            {
                Tick(match, 1);
                ids.AddRange(match.Missiles.Where(seen.Add).Select(missile => missile.Id));
            }

            Assert.That(ids, Has.Count.GreaterThan(nations.Length));
            Assert.That(ids, Is.Unique);
        }

        [Test]
        public void LaunchedWarheadImpactsAndDamagesTargetCityByItsYield()
        {
            EntityId attacker = NewPlayer();
            EntityId target = NewPlayer();
            MatchModel match = CreateMatch(roundEndTick: 100000, attacker, target);

            WarheadType warhead = WarheadType.Mt20;
            match.Nations[attacker].ReadyWarheads.Add(warhead);

            Assert.That(Launch(match, attacker, warhead, target, cityIndex: 0).IsSuccess, Is.True);
            Assert.That(match.Nations[attacker].ReadyWarheads, Is.Empty);
            Assert.That(match.Missiles.Count, Is.EqualTo(1));

            Tick(match, MatchModel.MissileTravelTicks);

            Assert.That(match.Missiles, Is.Empty);
            Assert.That(match.Nations[target].Cities[0].Population,
                Is.EqualTo(MatchModel.PopulationPerCity - MatchModel.GetWarheadSpec(warhead).Megatons));
        }

        [Test]
        public void DestroyingAllCitiesEliminatesNationAndEndsRound()
        {
            EntityId attacker = NewPlayer();
            EntityId target = NewPlayer();
            MatchModel match = CreateMatch(roundEndTick: 100000, attacker, target);

            // The target has a single city, which one warhead destroys.
            WarheadType warhead = WarheadType.Mt10;
            MatchNationState targetNation = match.Nations[target];
            targetNation.Cities.Clear();
            targetNation.Cities.Add(new CityState(MatchModel.GetWarheadSpec(warhead).Megatons));

            match.Nations[attacker].ReadyWarheads.Add(warhead);
            Assert.That(Launch(match, attacker, warhead, target, cityIndex: 0).IsSuccess, Is.True);

            Tick(match, MatchModel.MissileTravelTicks);

            Assert.That(targetNation.IsEliminated, Is.True);
            Assert.That(match.Phase, Is.EqualTo(MatchPhase.Ended));
            Assert.That(match.Winner, Is.EqualTo(attacker));
        }

        [Test]
        public void BotsSpreadFireAcrossDistinctEnemies()
        {
            EntityId human = NewPlayer();
            EntityId[] bots = { NewCpu(), NewCpu(), NewCpu() };

            MatchModel match = CreateMatch(roundEndTick: 100000, bots.Prepend(human).ToArray());

            Tick(match, 700);

            int damagedNations = match.Nations.Values.Count(nation => nation.TotalPopulation < MatchModel.TotalPopulationPerNation);
            Assert.That(damagedNations, Is.GreaterThanOrEqualTo(2));
        }

        /// <summary>
        /// Two player nations launch nothing by themselves, so every launch in this test is made by the CPU.
        /// </summary>
        [Test]
        public void TheCpuPlaysATakenOverNationUntilHandedBack()
        {
            EntityId absent = NewPlayer();
            EntityId target = NewPlayer();
            MatchModel match = CreateMatch(roundEndTick: 100000, absent, target);

            Tick(match, 700);
            Assert.That(match.Nations[absent].LaunchCount, Is.EqualTo(0));

            Assert.That(new MatchSetCpuControl(absent, isCpuControlled: true).InvokeExecute(match, commit: true), Is.EqualTo(MetaActionResult.Success));
            Tick(match, 700);
            int launchesByCpu = match.Nations[absent].LaunchCount;
            Assert.That(launchesByCpu, Is.GreaterThan(0));
            Assert.That(match.Nations[target].LaunchCount, Is.EqualTo(0));

            new MatchSetCpuControl(absent, isCpuControlled: false).InvokeExecute(match, commit: true);
            Tick(match, 700);
            Assert.That(match.Nations[absent].LaunchCount, Is.EqualTo(launchesByCpu));
        }

        [Test]
        public void OnlyASeatedPlayersNationCanBeTakenOver()
        {
            EntityId cpu = NewCpu();
            MatchModel match = CreateMatch(roundEndTick: 100000, NewPlayer(), cpu);

            Assert.That(new MatchSetCpuControl(cpu, isCpuControlled: false).InvokeExecute(match, commit: true), Is.EqualTo(MatchActionResults.NotAParticipant));
            Assert.That(new MatchSetCpuControl(NewPlayer(), isCpuControlled: true).InvokeExecute(match, commit: true), Is.EqualTo(MatchActionResults.NotAParticipant));
            Assert.That(match.Nations[cpu].IsCpuControlled, Is.False);
        }

        [Test]
        public void TimerFallbackPicksMostPopulationAmongSurvivors()
        {
            EntityId leader = NewPlayer();
            EntityId trailer = NewPlayer();
            EntityId dead = NewPlayer();
            MatchModel match = CreateMatch(roundEndTick: 10, leader, trailer, dead);

            match.Nations[trailer].Cities[0].Population = 10; // alive but behind
            foreach (CityState city in match.Nations[dead].Cities)
                city.Population = 0;                          // already out of the running

            Tick(match, 10);

            Assert.That(match.Phase, Is.EqualTo(MatchPhase.Ended));
            Assert.That(match.Winner, Is.EqualTo(leader));
        }

        [Test]
        public void MutualAnnihilationHasNoWinner()
        {
            EntityId a = NewPlayer();
            EntityId b = NewPlayer();
            MatchModel match = CreateMatch(roundEndTick: 100000, a, b);

            // Each nation has a single city, which one warhead destroys. Both missiles land on the same tick.
            WarheadType warhead = WarheadType.Mt10;
            foreach (EntityId id in new[] { a, b })
            {
                match.Nations[id].Cities.Clear();
                match.Nations[id].Cities.Add(new CityState(MatchModel.GetWarheadSpec(warhead).Megatons));
                match.Nations[id].ReadyWarheads.Add(warhead);
            }

            Assert.That(Launch(match, a, warhead, b, 0).IsSuccess, Is.True);
            Assert.That(Launch(match, b, warhead, a, 0).IsSuccess, Is.True);

            Tick(match, MatchModel.MissileTravelTicks);

            Assert.That(match.Nations[a].IsEliminated, Is.True);
            Assert.That(match.Nations[b].IsEliminated, Is.True);
            Assert.That(match.Phase, Is.EqualTo(MatchPhase.Ended));
            Assert.That(match.Winner, Is.EqualTo(EntityId.None));
        }

        [Test]
        public void LaunchesTheRulesForbidAreRefused()
        {
            EntityId attacker = NewPlayer();
            EntityId target = NewPlayer();
            MatchModel match = CreateMatch(roundEndTick: 10, attacker, target);

            Assert.That(Launch(match, attacker, WarheadType.Mt10, target, 0), Is.EqualTo(MatchActionResults.WarheadNotReady), "warhead not ready");
            match.Nations[attacker].ReadyWarheads.Add(WarheadType.Mt10);
            Assert.That(Launch(match, attacker, WarheadType.Mt10, attacker, 0), Is.EqualTo(MatchActionResults.InvalidTarget), "own city");
            Assert.That(Launch(match, NewPlayer(), WarheadType.Mt10, target, 0), Is.EqualTo(MatchActionResults.NotAParticipant), "launcher not in the match");
            Assert.That(match.Missiles, Is.Empty);
        }

        /// <summary>
        /// The server decides who launches: an owner the client wrote into the action is replaced by the sender, so a
        /// client cannot fire another nation's warheads.
        /// </summary>
        [Test]
        public void ALaunchWithAForgedOwnerIsMadeByTheSender()
        {
            EntityId sender = NewPlayer();
            EntityId victim = NewPlayer();
            EntityId target = NewPlayer();
            MatchModel match = CreateMatch(roundEndTick: 10, sender, victim, target);
            match.Nations[victim].ReadyWarheads.Add(WarheadType.Mt10);

            MatchLaunchMissile forged = new MatchLaunchMissile(WarheadType.Mt10, target, 0);
            forged.ValidateOnServer(victim);
            byte[] bytes = MetaSerialization.SerializeTagged<ModelAction>(forged, MetaSerializationFlags.SendOverNetwork, logicVersion: null);
            MatchLaunchMissile received = (MatchLaunchMissile)MetaSerialization.DeserializeTagged<ModelAction>(bytes, MetaSerializationFlags.SendOverNetwork, resolver: null, logicVersion: null);

            Assert.That(received.ValidateOnServer(sender), Is.True);
            Assert.That(received.Owner, Is.EqualTo(sender));
            Assert.That(received.InvokeExecute(match, commit: true), Is.EqualTo(MatchActionResults.WarheadNotReady));
            Assert.That(match.Nations[victim].HasReady(WarheadType.Mt10), Is.True);
            Assert.That(match.Missiles, Is.Empty);
        }

        /// <summary>
        /// A client that joins mid-round receives the match as serialized state and then ticks it in step with the
        /// server. Every field the rules read must therefore survive serialization. The CPU nations' launches depend
        /// on most of the state, so a field that is lost makes the copy diverge from the original.
        /// </summary>
        [Test]
        public void ASerializedCopyOfAMatchRunsInStepWithTheOriginal()
        {
            EntityId human = NewPlayer();
            EntityId[] cpus = { NewCpu(), NewCpu(), NewCpu() };
            MatchModel original = CreateMatch(roundEndTick: MatchModel.RoundDurationTicks, cpus.Prepend(human).ToArray());
            foreach (CityState city in original.Nations.Values.SelectMany(nation => nation.Cities))
                city.Population = 1_000_000; // nobody is eliminated, so everyone fires all along
            Tick(original, 200);
            Assert.That(original.Missiles, Is.Not.Empty, "the copy is taken with missiles in flight");

            MatchModel copy = (MatchModel)MetaSerialization.CloneTagged<IMultiplayerModel>(original, MetaSerializationFlags.SendOverNetwork, logicVersion: null, resolver: null);
            int launchesBefore = original.Nations.Values.Sum(nation => nation.LaunchCount);

            for (int tick = 0; tick < 300; tick++)
            {
                // The human fires whatever is ready, on both copies, as the server and a client would.
                if (original.Nations[human].ReadyWarheads.Count > 0)
                {
                    WarheadType warhead = original.Nations[human].ReadyWarheads[0];
                    EntityId target = original.Nations.First(entry => entry.Key != human && !entry.Value.IsEliminated).Key;
                    int city = original.Nations[target].GetAliveCityIndices()[0];
                    Assert.That(Launch(original, human, warhead, target, city), Is.EqualTo(MetaActionResult.Success));
                    Assert.That(Launch(copy, human, warhead, target, city), Is.EqualTo(MetaActionResult.Success));
                }

                Tick(original, 1);
                Tick(copy, 1);
                Assert.That(Checksum(copy), Is.EqualTo(Checksum(original)), $"the copy diverged at tick {original.CurrentTick}");
            }

            Assert.That(original.Nations.Values.Sum(nation => nation.LaunchCount), Is.GreaterThan(launchesBefore + 1), "nations kept launching after the copy");
            Assert.That(PrettyPrint.Verbose(copy).ToString(), Is.EqualTo(PrettyPrint.Verbose(original).ToString()));
        }

        /// <summary>
        /// A nation's population split adds up to the total, gives every city a fair share (a weight of at least 35
        /// against at most 134 for the others), and is the same for the same seed.
        /// </summary>
        [Test]
        public void ThePopulationSplitAddsUpAndRepeatsForTheSameSeed()
        {
            for (ulong seed = 1; seed <= 200; seed++)
            {
                int[] split = MatchModel.SplitPopulationRandomly(MatchModel.TotalPopulationPerNation, MatchModel.CitiesPerNation, RandomPCG.CreateFromSeed(seed));

                Assert.That(split.Sum(), Is.EqualTo(MatchModel.TotalPopulationPerNation));
                Assert.That(split.Min(), Is.GreaterThanOrEqualTo(MatchModel.TotalPopulationPerNation * 35 / (35 + 3 * 134)));
                Assert.That(MatchModel.SplitPopulationRandomly(MatchModel.TotalPopulationPerNation, MatchModel.CitiesPerNation, RandomPCG.CreateFromSeed(seed)), Is.EqualTo(split));
            }
        }

        static byte[] Checksum(MatchModel model)
            => MetaSerialization.SerializeTagged(model, MetaSerializationFlags.ComputeChecksum, logicVersion: null);
    }
}

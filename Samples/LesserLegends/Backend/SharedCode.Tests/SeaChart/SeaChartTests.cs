using Metaplay.Core;
using Metaplay.Core.Model;
using Metaplay.Core.MultiplayerEntity;
using Metaplay.Core.Serialization;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;

namespace Game.Logic.Tests
{
    /// <summary>
    /// The Sea Chart's model: what one <see cref="SeaChartApplyChanges"/> does to it, and what its clock removes. Every
    /// client replays both, so they must give the same chart everywhere.
    /// </summary>
    [TestFixture]
    public class SeaChartTests
    {
        static readonly HeroId   Thessa = BattleTestHelper.Thessa;
        static readonly HeroId   Evadne = BattleTestHelper.Evadne;
        static readonly IslandId Agora  = IslandId.FromString("agora");

        static readonly EntityId Alice   = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId Bob     = EntityId.Create(EntityKindCore.Player, 2);
        static readonly EntityId Battle1 = EntityId.Create(EntityKindGame.Battle, 1);

        static readonly MetaTime Start = MetaTime.FromMillisecondsSinceEpoch(1_800_000_000_000);

        static SeaChartModel NewChart()
        {
            SeaChartModel chart = new SeaChartModel();
            ((IMultiplayerModel)chart).ResetTime(Start);
            return chart;
        }

        static void Advance(SeaChartModel chart, MetaDuration duration)
        {
            long ticks = duration.Milliseconds * chart.TicksPerSecond / 1000;
            for (long tick = 0; tick < ticks; tick++)
                chart.Tick(NullChecksumEvaluator.Context);
        }

        static ChartShip Ship(EntityId player, ShipState state = ShipState.Port, HeroId hero = null, EntityId battle = default)
            => new ChartShip { PlayerId = player, Name = player.ToString(), Hero = hero ?? Thessa, Level = 3, State = state, Battle = battle };

        static ChartBattleProgress Progress(int round, LegendTier tier = LegendTier.None, bool ended = false)
            => new ChartBattleProgress { Round = round, Score = round * 10, Tier = tier, Ended = ended };

        /// <summary>A battle of Alice and the sidekick.</summary>
        static ChartBattle Battle(ChartBattleProgress progress)
        {
            ChartBattle battle = new ChartBattle { Id = Battle1, Island = Agora, Progress = progress };
            battle.Party.Add(new ChartPartyMember { PlayerId = Alice, Name = "Alice", Hero = Thessa });
            battle.Party.Add(new ChartPartyMember { PlayerId = EntityId.None, Name = "Evadne", Hero = Evadne });
            return battle;
        }

        static void Apply(SeaChartModel chart, SeaChartApplyChanges changes)
        {
            MetaActionResult result = changes.InvokeExecute(chart, commit: true);
            Assert.That(result.IsSuccess, Is.True);
        }

        /// <summary>A chart where Alice's battle has just ended with the given tier, so her ship flies it.</summary>
        static SeaChartModel ChartAfterBattle(LegendTier tier)
        {
            SeaChartModel chart = NewChart();
            Apply(chart, new SeaChartApplyChanges { Ships = { Ship(Alice, ShipState.Battle, battle: Battle1), Ship(Bob) }, NewBattles = { Battle(Progress(3)) } });
            Apply(chart, new SeaChartApplyChanges { Progress = { new ChartBattleUpdate(Battle1, Progress(9, tier, ended: true)) } });
            return chart;
        }

        #region The action

        [Test]
        public void Ship_IsAddedAndReplaced()
        {
            SeaChartModel chart = NewChart();
            Apply(chart, new SeaChartApplyChanges { Ships = { Ship(Alice), Ship(Bob) } });
            Apply(chart, new SeaChartApplyChanges { Ships = { Ship(Alice, ShipState.Searching, Evadne) } });

            Assert.That(chart.Ships.Keys, Is.EqualTo(new[] { Alice, Bob }));
            Assert.That(chart.Ships[Alice].State, Is.EqualTo(ShipState.Searching));
            Assert.That(chart.Ships[Alice].Hero, Is.EqualTo(Evadne));
        }

        [Test]
        public void Ship_KeepsItsPennantThroughAReport()
        {
            SeaChartModel chart = ChartAfterBattle(LegendTier.Song);
            ChartShip report = Ship(Alice, ShipState.Port);

            Apply(chart, new SeaChartApplyChanges { Ships = { report } });

            Assert.That(chart.Ships[Alice].State, Is.EqualTo(ShipState.Port));
            Assert.That(chart.Ships[Alice].Pennant, Is.EqualTo(LegendTier.Song));
            // The chart holds its own copy, not the object the action carried.
            Assert.That(chart.Ships[Alice], Is.Not.SameAs(report));
            Assert.That(report.Pennant, Is.EqualTo(LegendTier.None));
        }

        [Test]
        public void GoneShip_IsRemoved()
        {
            SeaChartModel chart = NewChart();
            Apply(chart, new SeaChartApplyChanges { Ships = { Ship(Alice), Ship(Bob) } });
            Apply(chart, new SeaChartApplyChanges { ShipsGone = { Alice } });

            Assert.That(chart.Ships.Keys, Is.EqualTo(new[] { Bob }));
        }

        [Test]
        public void NewBattle_IsAddedWithItsPartyOnTheChartsClock()
        {
            SeaChartModel chart = NewChart();
            Advance(chart, MetaDuration.FromSeconds(5));
            Apply(chart, new SeaChartApplyChanges { NewBattles = { Battle(Progress(2)) } });

            ChartBattle shown = chart.Battles[Battle1];
            Assert.That(shown.Island, Is.EqualTo(Agora));
            Assert.That(shown.Party.Select(member => member.Hero), Is.EqualTo(new[] { Thessa, Evadne }));
            Assert.That(shown.Progress.Round, Is.EqualTo(2));
            Assert.That(shown.HeardAt, Is.EqualTo(chart.CurrentTime));
        }

        [Test]
        public void Progress_UpdatesAKnownBattleAndIsIgnoredForAnUnknownOne()
        {
            SeaChartModel chart = NewChart();
            Apply(chart, new SeaChartApplyChanges { NewBattles = { Battle(Progress(2)) } });
            EntityId unknown = EntityId.Create(EntityKindGame.Battle, 2);

            Apply(chart, new SeaChartApplyChanges { Progress = { new ChartBattleUpdate(Battle1, Progress(4)), new ChartBattleUpdate(unknown, Progress(7)) } });

            Assert.That(chart.Battles[Battle1].Progress.Round, Is.EqualTo(4));
            Assert.That(chart.Battles.ContainsKey(unknown), Is.False);
        }

        [Test]
        public void EndingBattle_RaisesItsTierOnThePartysOnlineShips()
        {
            SeaChartModel chart = ChartAfterBattle(LegendTier.Legend);

            Assert.That(chart.Ships[Alice].Pennant, Is.EqualTo(LegendTier.Legend));
            Assert.That(chart.Ships[Alice].PennantUntil, Is.EqualTo(chart.CurrentTime + SeaChartModel.PennantDuration));
            Assert.That(chart.Ships[Bob].Pennant, Is.EqualTo(LegendTier.None), "Bob was not in the battle");
            Assert.That(chart.Battles[Battle1].EndedAt, Is.EqualTo(chart.CurrentTime));
        }

        [Test]
        public void EndingBattle_WithNoTier_RaisesNoPennant()
        {
            SeaChartModel chart = ChartAfterBattle(LegendTier.None);

            Assert.That(chart.Ships[Alice].Pennant, Is.EqualTo(LegendTier.None));
            Assert.That(chart.Battles[Battle1].Progress.Ended, Is.True);
        }

        [Test]
        public void BattleFirstSeenEnded_RaisesItsPennant()
        {
            SeaChartModel chart = NewChart();
            Apply(chart, new SeaChartApplyChanges { Ships = { Ship(Alice) }, NewBattles = { Battle(Progress(9, LegendTier.Footnote, ended: true)) } });

            Assert.That(chart.Ships[Alice].Pennant, Is.EqualTo(LegendTier.Footnote));
            Assert.That(chart.Battles[Battle1].EndedAt, Is.EqualTo(chart.CurrentTime));
        }

        #endregion

        #region The clock

        [Test]
        public void EndedBattle_StaysForItsLingerAndThenGoes()
        {
            SeaChartModel chart = ChartAfterBattle(LegendTier.Song);

            Advance(chart, SeaChartModel.EndedBattleLinger - MetaDuration.FromSeconds(1));
            Assert.That(chart.Battles.ContainsKey(Battle1), Is.True);

            Advance(chart, MetaDuration.FromSeconds(1));
            Assert.That(chart.Battles.ContainsKey(Battle1), Is.False);
        }

        [Test]
        public void Pennant_IsLoweredWhenItExpires()
        {
            SeaChartModel chart = ChartAfterBattle(LegendTier.Song);

            Advance(chart, SeaChartModel.PennantDuration - MetaDuration.FromSeconds(1));
            Assert.That(chart.Ships[Alice].Pennant, Is.EqualTo(LegendTier.Song));

            Advance(chart, MetaDuration.FromSeconds(1));
            Assert.That(chart.Ships[Alice].Pennant, Is.EqualTo(LegendTier.None));
            Assert.That(chart.Ships.ContainsKey(Alice), Is.True, "the ship stays; only its pennant goes");
        }

        [Test]
        public void BattleThatStopsReporting_GoesAfterTheMaximumSilence()
        {
            SeaChartModel chart = NewChart();
            Apply(chart, new SeaChartApplyChanges { NewBattles = { Battle(Progress(2)) } });

            Advance(chart, SeaChartModel.MaxBattleSilence - MetaDuration.FromSeconds(1));
            Assert.That(chart.Battles.ContainsKey(Battle1), Is.True);

            Advance(chart, MetaDuration.FromSeconds(1));
            Assert.That(chart.Battles.ContainsKey(Battle1), Is.False);
        }

        [Test]
        public void BattleThatKeepsReporting_StaysPastTheMaximumSilence()
        {
            SeaChartModel chart = NewChart();
            Apply(chart, new SeaChartApplyChanges { NewBattles = { Battle(Progress(2)) } });

            Advance(chart, SeaChartModel.MaxBattleSilence - MetaDuration.FromSeconds(1));
            Apply(chart, new SeaChartApplyChanges { Progress = { new ChartBattleUpdate(Battle1, Progress(3)) } });
            Advance(chart, SeaChartModel.MaxBattleSilence - MetaDuration.FromSeconds(1));
            Assert.That(chart.Battles.ContainsKey(Battle1), Is.True, "the update restarts the silence");

            Advance(chart, MetaDuration.FromSeconds(1));
            Assert.That(chart.Battles.ContainsKey(Battle1), Is.False);
        }

        [Test]
        public void Clock_ChangingSomething_TellsTheListener()
        {
            SeaChartModel chart = ChartAfterBattle(LegendTier.Song);
            CountingListener listener = new CountingListener();
            chart.ClientListener = listener;

            Advance(chart, MetaDuration.FromSeconds(1));
            Assert.That(listener.Changes, Is.EqualTo(0), "nothing ran its course yet");

            Advance(chart, SeaChartModel.EndedBattleLinger);
            Assert.That(listener.Changes, Is.EqualTo(1));
        }

        class CountingListener : ISeaChartModelClientListener
        {
            public int Changes;
            public void OnChartChanged() => Changes++;
        }

        #endregion

        #region Serialization

        static T RoundTrip<T>(T value)
        {
            byte[] bytes = MetaSerialization.SerializeTagged<T>(value, MetaSerializationFlags.SendOverNetwork, logicVersion: null);
            return MetaSerialization.DeserializeTagged<T>(bytes, MetaSerializationFlags.SendOverNetwork, resolver: null, logicVersion: null);
        }

        [Test]
        public void Chart_SurvivesTheRoundTrip()
        {
            SeaChartModel original = ChartAfterBattle(LegendTier.Song);
            Apply(original, new SeaChartApplyChanges { Ships = { new ChartShip { PlayerId = Bob, Name = "Bob", Hero = Evadne, Level = 2, State = ShipState.Searching, SearchEndsAt = Start + MetaDuration.FromSeconds(20) } } });

            SeaChartModel restored = RoundTrip<IMultiplayerModel>(original) as SeaChartModel;

            Assert.That(restored, Is.Not.Null);
            Assert.That(PrettyPrint.Verbose(restored).ToString(), Is.EqualTo(PrettyPrint.Verbose(original).ToString()));
            Assert.That(restored.Ships[Bob].SearchEndsAt, Is.EqualTo(original.Ships[Bob].SearchEndsAt));
            Assert.That(restored.Battles[Battle1].Party.Count, Is.EqualTo(2));
        }

        [TestCase(BattleOutcome.Completed, true)]
        [TestCase(BattleOutcome.Retreated, true)]
        [TestCase(BattleOutcome.Wiped,     false)]
        [TestCase(BattleOutcome.Abandoned, false)]
        public void EndedBattle_IsWonByItsOutcome_NotItsTier(BattleOutcome outcome, bool won)
        {
            foreach (LegendTier tier in new[] { LegendTier.None, LegendTier.Song })
            {
                ChartBattleProgress progress = Progress(9, tier, ended: true);
                progress.Outcome = outcome;
                Assert.That(progress.Won, Is.EqualTo(won), $"{outcome} with tier {tier}");
            }
        }

        [Test]
        public void RunningBattle_IsNotWon()
            => Assert.That(Progress(3, LegendTier.Legend).Won, Is.False);

        [Test]
        public void Action_SurvivesTheRoundTrip()
        {
            SeaChartApplyChanges action = new SeaChartApplyChanges();
            action.Ships.Add(Ship(Alice, ShipState.Battle, battle: Battle1));
            action.ShipsGone.Add(Bob);
            action.NewBattles.Add(Battle(Progress(1)));
            action.Progress.Add(new ChartBattleUpdate(Battle1, Progress(2, LegendTier.Footnote)));

            ModelAction restored = RoundTrip<ModelAction>(action);

            Assert.That(restored, Is.InstanceOf<SeaChartApplyChanges>());
            Assert.That(PrettyPrint.Verbose(restored).ToString(), Is.EqualTo(PrettyPrint.Verbose(action).ToString()));
        }

        #endregion
    }
}

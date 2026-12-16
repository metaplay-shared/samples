using Game.Logic;
using Game.Logic.Tests;
using Game.Server.SeaChart;
using Metaplay.Core;
using Metaplay.Core.MultiplayerEntity;
using NUnit.Framework;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Game.Server.Tests
{
    /// <summary>
    /// How the Sea Chart's host turns reports into updates: <see cref="SeaChartPending"/> gathers reports and sends
    /// only what the chart does not show yet, and <see cref="SeaChartReports"/> says what a battle shows.
    /// </summary>
    [TestFixture]
    public class SeaChartHostTests
    {
        static readonly EntityId Alice   = EntityId.Create(EntityKindCore.Player, 1);
        static readonly EntityId Bob     = EntityId.Create(EntityKindCore.Player, 2);
        static readonly EntityId Battle1 = EntityId.Create(EntityKindGame.Battle, 1);

        SharedGameConfig _config;

        [OneTimeSetUp]
        public async Task LoadConfig()
        {
            _config = await TestGameConfig.LoadSharedAsync();
        }

        static SeaChartModel NewChart()
        {
            SeaChartModel chart = new SeaChartModel();
            ((IMultiplayerModel)chart).ResetTime(MetaTime.FromMillisecondsSinceEpoch(1_800_000_000_000));
            return chart;
        }

        static ChartShip Ship(EntityId player, ShipState state = ShipState.Port)
            => new ChartShip { PlayerId = player, Name = "P", Hero = BattleTestHelper.Thessa, Level = 1, State = state };

        static ChartBattle Battle(int round)
        {
            ChartBattle battle = new ChartBattle { Id = Battle1, Island = IslandId.FromString("agora"), Progress = new ChartBattleProgress { Round = round } };
            battle.Party.Add(new ChartPartyMember { PlayerId = Alice, Name = "Alice", Hero = BattleTestHelper.Thessa });
            return battle;
        }

        /// <summary>Take what is gathered and run it on the chart, as the host does. Returns what was taken.</summary>
        static SeaChartApplyChanges Flush(SeaChartPending pending, SeaChartModel chart)
        {
            SeaChartApplyChanges changes = pending.Take(chart);
            changes?.InvokeExecute(chart, commit: true);
            return changes;
        }

        #region Gathering reports

        [Test]
        public void NothingGathered_GivesNoUpdate()
        {
            Assert.That(new SeaChartPending().Take(NewChart()), Is.Null);
        }

        [Test]
        public void SeveralReportsOfAShip_AreSentOnceAsTheNewest()
        {
            SeaChartPending pending = new SeaChartPending();
            pending.ReportShip(Ship(Alice, ShipState.Port));
            pending.ReportShip(Ship(Alice, ShipState.Searching));
            pending.ReportShip(Ship(Alice, ShipState.Battle));

            SeaChartApplyChanges changes = pending.Take(NewChart());

            Assert.That(changes.Ships.Count, Is.EqualTo(1));
            Assert.That(changes.Ships[0].State, Is.EqualTo(ShipState.Battle));
        }

        [Test]
        public void ReportTheChartAlreadyShows_GivesNoUpdate()
        {
            SeaChartModel   chart   = NewChart();
            SeaChartPending pending = new SeaChartPending();
            pending.ReportShip(Ship(Alice));
            pending.ReportBattle(Battle(2));
            Flush(pending, chart);

            pending.ReportShip(Ship(Alice));
            pending.ReportBattle(Battle(2));

            Assert.That(pending.Take(chart), Is.Null);
        }

        [Test]
        public void Take_EmptiesTheBuffer()
        {
            SeaChartModel   chart   = NewChart();
            SeaChartPending pending = new SeaChartPending();
            pending.ReportShip(Ship(Alice));

            Assert.That(pending.Take(chart), Is.Not.Null);
            Assert.That(pending.IsEmpty, Is.True);
            Assert.That(pending.Take(chart), Is.Null);
        }

        [Test]
        public void ShipGoneThenReported_IsSentAsTheReport()
        {
            SeaChartModel   chart   = NewChart();
            SeaChartPending pending = new SeaChartPending();
            pending.ReportShip(Ship(Alice));
            Flush(pending, chart);

            pending.ShipGone(Alice);
            pending.ReportShip(Ship(Alice, ShipState.Searching));
            SeaChartApplyChanges changes = Flush(pending, chart);

            Assert.That(changes.ShipsGone, Is.Empty);
            Assert.That(changes.Ships.Single().State, Is.EqualTo(ShipState.Searching));
            Assert.That(chart.Ships.ContainsKey(Alice), Is.True);
        }

        [Test]
        public void ShipReportedThenGone_IsSentAsGone()
        {
            SeaChartModel   chart   = NewChart();
            SeaChartPending pending = new SeaChartPending();
            pending.ReportShip(Ship(Alice));
            Flush(pending, chart);

            pending.ReportShip(Ship(Alice, ShipState.Searching));
            pending.ShipGone(Alice);
            SeaChartApplyChanges changes = Flush(pending, chart);

            Assert.That(changes.Ships, Is.Empty);
            Assert.That(changes.ShipsGone, Is.EqualTo(new[] { Alice }));
            Assert.That(chart.Ships.ContainsKey(Alice), Is.False);
        }

        [Test]
        public void ShipGoneThatTheChartNeverShowed_GivesNoUpdate()
        {
            SeaChartPending pending = new SeaChartPending();
            pending.ReportShip(Ship(Bob));
            pending.ShipGone(Bob);

            Assert.That(pending.Take(NewChart()), Is.Null);
        }

        [Test]
        public void KnownBattle_IsSentAsItsProgressOnly()
        {
            SeaChartModel   chart   = NewChart();
            SeaChartPending pending = new SeaChartPending();
            pending.ReportBattle(Battle(2));
            SeaChartApplyChanges first = Flush(pending, chart);
            Assert.That(first.NewBattles.Count, Is.EqualTo(1), "an unknown battle is sent whole");

            pending.ReportBattle(Battle(3));
            SeaChartApplyChanges second = Flush(pending, chart);

            Assert.That(second.NewBattles, Is.Empty);
            Assert.That(second.Progress.Single().Id, Is.EqualTo(Battle1));
            Assert.That(second.Progress.Single().Progress.Round, Is.EqualTo(3));
            Assert.That(chart.Battles[Battle1].Progress.Round, Is.EqualTo(3));
        }

        [Test]
        public void BattleTheChartForgot_IsSentWholeAgain()
        {
            SeaChartPending pending = new SeaChartPending();
            pending.ReportBattle(Battle(2));
            Flush(pending, NewChart());

            // A new host starts with an empty chart. The battle's next report brings back all of it.
            SeaChartModel restarted = NewChart();
            pending.ReportBattle(Battle(3));
            SeaChartApplyChanges changes = Flush(pending, restarted);

            Assert.That(changes.NewBattles.Single().Party.Count, Is.EqualTo(1));
            Assert.That(restarted.Battles[Battle1].Progress.Round, Is.EqualTo(3));
        }

        #endregion

        #region The newest report of each player

        [Test]
        public void LastShip_IsTheNewestReport()
        {
            SeaChartLastShips last = new SeaChartLastShips();
            last.Record(Ship(Alice, ShipState.Port));
            last.Record(Ship(Alice, ShipState.Searching));

            Assert.That(last.ShipOf(Alice).State, Is.EqualTo(ShipState.Searching));
            Assert.That(last.ShipOf(Bob), Is.Null);
        }

        [Test]
        public void LastShip_ANewerReportIsNotForgottenByAnOlderRemoval()
        {
            // A removal scheduled for an earlier report, or for the end of an earlier session, finds a newer report and
            // keeps it, so the session that report came from still finds its ship.
            SeaChartLastShips last  = new SeaChartLastShips();
            long              older = last.Record(Ship(Alice, ShipState.Port));
            last.Record(Ship(Alice, ShipState.Searching));

            Assert.That(last.Forget(Alice, older), Is.False);
            Assert.That(last.ShipOf(Alice).State, Is.EqualTo(ShipState.Searching));
        }

        [Test]
        public void LastShip_IsForgottenByTheRemovalOfTheNewestReport()
        {
            SeaChartLastShips last   = new SeaChartLastShips();
            long              newest = last.Record(Ship(Alice));

            Assert.That(last.Forget(Alice, newest), Is.True);
            Assert.That(last.ShipOf(Alice), Is.Null);
            Assert.That(last.Count, Is.EqualTo(0));
        }

        [Test]
        public void LastShip_PutBackAfterAnEarlierSessionsEnd_ShowsTheShipAgain()
        {
            // The new session's report reaches the host before the old session's end, which takes the ship away. The
            // host puts the newest report back as the new session arrives.
            SeaChartModel     chart   = NewChart();
            SeaChartPending   pending = new SeaChartPending();
            SeaChartLastShips last    = new SeaChartLastShips();
            pending.ReportShip(Ship(Alice));
            Flush(pending, chart);

            ChartShip report = Ship(Alice, ShipState.Searching);
            last.Record(report);
            pending.ReportShip(report);
            pending.ShipGone(Alice);
            Flush(pending, chart);
            Assume.That(chart.Ships.ContainsKey(Alice), Is.False, "test setup: the late session end took the ship away");

            pending.ReportShip(last.ShipOf(Alice));
            Flush(pending, chart);

            Assert.That(chart.Ships[Alice].State, Is.EqualTo(ShipState.Searching));
        }

        [Test]
        public void LastShip_OfAPlayerWhoseClientIsAway_IsNotShownUntilTheClientIsBack()
        {
            SeaChartLastShips last = new SeaChartLastShips();
            last.Record(Ship(Alice, ShipState.Port));

            Assert.That(last.SetAway(Alice, true), Is.True);
            Assert.That(last.SetAway(Alice, true), Is.False, "telling it twice changes nothing");
            Assert.That(last.ShownShipOf(Alice), Is.Null);

            // A report that arrives meanwhile is kept, and is what comes back.
            last.Record(Ship(Alice, ShipState.Searching));
            Assert.That(last.ShownShipOf(Alice), Is.Null);
            Assert.That(last.SetAway(Alice, false), Is.True);
            Assert.That(last.ShownShipOf(Alice).State, Is.EqualTo(ShipState.Searching));
        }

        #endregion

        #region What a battle shows

        [Test]
        public void BattleInMuster_ShowsNothing()
        {
            BattleModel battle = BattleTestHelper.Create(_config);

            Assert.That(SeaChartReports.ProgressOf(battle), Is.Null);
        }

        [Test]
        public void StartedBattle_ShowsItsRoundAndParty()
        {
            BattleModel battle = BattleTestHelper.CreateStarted(_config);

            ChartBattleProgress progress = SeaChartReports.ProgressOf(battle).Value;
            ChartBattle         shown    = SeaChartReports.OfBattle(battle, progress);

            Assert.That(progress.Round, Is.EqualTo(battle.Round));
            Assert.That(progress.Ended, Is.False);
            Assert.That(progress.Outcome, Is.EqualTo(BattleOutcome.None));
            Assert.That(progress.DownMask, Is.EqualTo(0));
            Assert.That(shown.Island, Is.EqualTo(battle.Island));
            Assert.That(shown.Party.Select(member => member.PlayerId), Is.EqualTo(battle.Seats.Select(seat => seat.PlayerId)));
            Assert.That(shown.Party.Select(member => member.Hero), Is.EqualTo(battle.Seats.Select(seat => seat.Hero)));
        }

        [Test]
        public void ASeatWhosePlayerNeverCame_IsShownAsTheSidekick()
        {
            BattleModel battle = BattleTestHelper.Create(_config, timings: new BattleTimings { Muster = MetaDuration.FromSeconds(45), Turn = MetaDuration.FromSeconds(90) });
            BattleTestHelper.Arrive(battle, 0, seed: 1);
            new BattleSeatDeclined(1, seed: 1).InvokeExecute(battle, commit: true);

            ChartBattle shown = SeaChartReports.OfBattle(battle, SeaChartReports.ProgressOf(battle).Value);

            Assert.That(shown.Party[0].PlayerId, Is.EqualTo(battle.Seats[0].PlayerId));
            Assert.That(shown.Party[1].PlayerId, Is.EqualTo(EntityId.None), "the declining player's ship gets no pennant from the battle");
            Assert.That(shown.Party[1].Name, Is.EqualTo(battle.Content.Heroes[battle.Seats[1].Hero].Name));
        }

        [Test]
        public void RunningBattle_ShowsTheTierItsScoreHasReached()
        {
            BattleModel battle = BattleTestHelper.CreateStarted(_config);
            IslandInfo  island = battle.IslandInfo;

            battle.Score = island.FootnoteScore - 1;
            Assert.That(SeaChartReports.ProgressOf(battle).Value.Tier, Is.EqualTo(LegendTier.None));
            battle.Score = island.SongScore;
            Assert.That(SeaChartReports.ProgressOf(battle).Value.Tier, Is.EqualTo(LegendTier.Song));
        }

        [Test]
        public void DownHero_SetsItsSeatsBit()
        {
            BattleModel battle = BattleTestHelper.CreateStarted(_config);
            battle.HeroFigure(1).Alive = false;

            Assert.That(SeaChartReports.ProgressOf(battle).Value.DownMask, Is.EqualTo(1 << 1));
        }

        [Test]
        public void StrongestEnemyOnTheIsland_ShowsAsTheBoss()
        {
            BattleModel battle = BattleTestHelper.CreateStarted(_config);
            Figure      enemy  = battle.Figures.FirstOrDefault(figure => !figure.IsHero && figure.Alive);
            Assume.That(enemy, Is.Not.Null, "test setup: round 1 should bring an enemy");
            Assert.That(SeaChartReports.ProgressOf(battle).Value.Boss, Is.EqualTo(enemy.Enemy == StrongestEnemy()));

            enemy.Enemy = StrongestEnemy();
            Assert.That(SeaChartReports.ProgressOf(battle).Value.Boss, Is.True);
        }

        EnemyId StrongestEnemy() => _config.Enemies.Values.OrderByDescending(enemy => enemy.Score).First().Id;

        [Test]
        public void EndedBattle_ShowsItsResult()
        {
            BattleModel battle = BattleTestHelper.CreateSidekicks(_config, seed: 7);
            BattleTestHelper.PlayOut(battle, seed: 7);
            Assume.That(battle.IsEnded, Is.True, "test setup: the battle should have ended");

            ChartBattleProgress progress = SeaChartReports.ProgressOf(battle).Value;

            Assert.That(progress.Ended, Is.True);
            Assert.That(progress.Score, Is.EqualTo(battle.Result.FinalScore));
            Assert.That(progress.Tier, Is.EqualTo(battle.Result.Tier));
            Assert.That(progress.Outcome, Is.EqualTo(battle.Result.Outcome));
            Assert.That(progress.DownMask, Is.EqualTo(0));
            Assert.That(progress.Boss, Is.False);
        }

        #endregion
    }
}

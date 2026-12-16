using Metaplay.Core;
using NUnit.Framework;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    /// <summary>
    /// Whole battles played by the sidekick policy in both seats. This is at once a fuzzer for the rules (every
    /// intent the policy sends must be accepted, and every battle must end), a determinism check, and the
    /// balance readout the config sheets are tuned against.
    /// </summary>
    [TestFixture]
    public class SelfPlayTests
    {
        static SharedGameConfig _config;

        [OneTimeSetUp]
        public async Task SetUp()
        {
            _config = await TestGameConfig.LoadSharedAsync();
        }

        static BattleModel Play(string island, ulong seed, int level = 10, Action<BattleModel> afterIntent = null)
        {
            BattleModel battle = BattleTestHelper.CreateSidekicks(_config, seed, level, island);
            BattleTestHelper.PlayOut(battle, seed, afterIntent: afterIntent);
            return battle;
        }

        [Test]
        public void EveryBattleEnds_OnEveryIsland()
        {
            foreach (IslandInfo island in _config.Islands.Values)
            {
                for (ulong seed = 1; seed <= 25; seed++)
                {
                    BattleModel battle = Play(island.Id.ToString(), seed);
                    Assert.That(battle.IsEnded, Is.True, $"{island.Id} seed {seed} did not end");
                    Assert.That(battle.Result.Outcome, Is.EqualTo(BattleOutcome.Completed).Or.EqualTo(BattleOutcome.Wiped));
                    Assert.That(battle.Round, Is.InRange(1, _config.Global.RoundCap));
                    Assert.That(battle.Score, Is.GreaterThanOrEqualTo(0));
                }
            }
        }

        [Test]
        public void SameSeed_PlaysTheSameBattle()
        {
            BattleModel first  = Play("agora", 77);
            BattleModel second = Play("agora", 77);

            Assert.That(second.Score, Is.EqualTo(first.Score));
            Assert.That(second.Round, Is.EqualTo(first.Round));
            Assert.That(second.ActionCount, Is.EqualTo(first.ActionCount));
            Assert.That(second.Result.FinalScore, Is.EqualTo(first.Result.FinalScore));
            for (int ndx = 0; ndx < first.Figures.Count; ndx++)
            {
                Assert.That(second.Figures[ndx].Pos, Is.EqualTo(first.Figures[ndx].Pos));
                Assert.That(second.Figures[ndx].Hp, Is.EqualTo(first.Figures[ndx].Hp));
            }
        }

        /// <summary>
        /// The readout the sheets are tuned against: the sidekick pair should usually survive past the earliest
        /// retreat, so a new player with a CPU partner gets a real fight.
        /// <para>
        /// The sidekick never retreats, so the readout also follows what a retreat would have banked at the start
        /// of each round it was allowed in, and prints the best of them: the score a party that left at the right
        /// moment would have had. Where that is well above the final score, staying to the end costs score.
        /// </para>
        /// </summary>
        [Test]
        public void SidekickPair_SurvivesPastTheEarliestRetreat()
        {
            const int Battles = 60;
            foreach (IslandInfo island in _config.Islands.Values)
            {
                int rounds = 0, score = 0, wipes = 0, kills = 0, gold = 0, renown = 0, downs = 0, bestExit = 0, bestExitRound = 0;
                Dictionary<LegendTier, int> tiers = new Dictionary<LegendTier, int>();
                // What the party meets at the start of each round, summed over the battles that got there.
                int cap = _config.Global.RoundCap;
                int[] reached = new int[cap + 1], health = new int[cap + 1], enemies = new int[cap + 1], banked = new int[cap + 1];
                for (ulong seed = 1; seed <= Battles; seed++)
                {
                    int exit = 0, exitRound = 0, seenRound = 0;
                    BattleModel battle = Play(island.Id.ToString(), seed * 7919, afterIntent: b =>
                    {
                        // The first intent of a round sees the board the party would retreat from.
                        if (b.IsEnded || b.Round == seenRound)
                            return;
                        seenRound = b.Round;
                        int leaving = BattleRules.ScoreKeptLeaving(b);
                        reached[b.Round]++;
                        health[b.Round]  += BattleRules.PartyHealth(b).Hp;
                        enemies[b.Round] += b.AliveEnemyCount;
                        banked[b.Round]  += leaving;
                        if (BattleRules.RetreatRoundReached(b) && leaving > exit)
                        {
                            exit      = leaving;
                            exitRound = b.Round;
                        }
                    });
                    exit = Math.Max(exit, battle.Result.FinalScore);
                    // Staying was best: the exit is the round after the last one played.
                    if (exit == battle.Result.FinalScore)
                        exitRound = battle.Result.Rounds + 1;
                    bestExit      += exit;
                    bestExitRound += exitRound;
                    downs         += battle.Heroes[0].Downs + battle.Heroes[1].Downs;
                    rounds += battle.Result.Rounds;
                    score  += battle.Result.FinalScore;
                    kills  += battle.Result.Kills;
                    gold   += battle.Result.Gold;
                    renown += battle.Result.Renown;
                    wipes  += battle.Result.Outcome == BattleOutcome.Wiped ? 1 : 0;
                    tiers[battle.Result.Tier] = tiers.GetValueOrDefault(battle.Result.Tier) + 1;
                }
                TestContext.Out.WriteLine(
                    $"{island.Id,-6}: rounds {rounds / (double)Battles:F1}, kills {kills / (double)Battles:F1}, final score {score / Battles}, renown {renown / Battles}, gold {gold / Battles}, wipes {wipes * 100 / Battles}%, downs {downs / (double)Battles:F1}, best exit {bestExit / Battles} at round {bestExitRound / (double)Battles:F1}, "
                    + $"none {tiers.GetValueOrDefault(LegendTier.None)} footnote {tiers.GetValueOrDefault(LegendTier.Footnote)} song {tiers.GetValueOrDefault(LegendTier.Song)} legend {tiers.GetValueOrDefault(LegendTier.Legend)}");
                string perRound = "";
                for (int round = 1; round <= cap; round++)
                {
                    int n = Math.Max(1, reached[round]);
                    perRound += $" | r{round}: {reached[round]} battles, health {health[round] / (double)n:F1}, enemies {enemies[round] / (double)n:F1}, score {banked[round] / n}";
                }
                TestContext.Out.WriteLine($"{island.Id,-6}  at the start of each round{perRound}");

                Assert.That(rounds / (double)Battles, Is.GreaterThan(_config.Global.EarliestRetreatRound), $"{island.Id}: the sidekick pair falls too early");
            }
        }
    }
}

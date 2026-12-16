using Metaplay.Core;
using NUnit.Framework;
using System.Threading.Tasks;

namespace Game.Logic.Tests
{
    [TestFixture, Explicit("Diagnostic: prints one self-played battle.")]
    public class TraceTests
    {
        class Printer : IBattleModelClientListener
        {
            public BattleModel Battle;
            public void OnActionExecuted() { }
            public void OnBattleEvent(BattleEvent ev)
            {
                string text = ev switch
                {
                    RoundStartedEvent e  => $"== Round {e.Round} score {Battle.Score}",
                    FigureSpawnedEvent e => $"   spawn #{e.FigureId} {e.Enemy} at {e.Pos}",
                    CardPlayedEvent e    => $"  seat {e.Seat} plays {e.Card} (card {Battle.Heroes[e.Seat].CardsPlayed} of the turn)",
                    CardsDrawnEvent e    => $"  seat {e.Seat} draws {e.Count}",
                    ShieldGainedEvent e  => $"    #{e.FigureId} shields {e.Amount}",
                    MovedEvent e         => $"    #{e.FigureId} moves to {e.Path[^1]} ({e.Path.Count} hexes)",
                    AttackEvent e        => $"    #{e.AttackerId} hits #{e.TargetId} for {e.Damage}{(e.Blocked > 0 ? $" ({e.Blocked} blocked)" : "")} -> hp {e.HpAfter}{(e.Felled ? " FELLED" : "")}",
                    HealedEvent e        => $"    #{e.HealerId} heals #{e.TargetId} {e.Amount} -> {e.HpAfter}",
                    PushedEvent e        => $"    #{e.FigureId} pushed to {e.Path[^1]}",
                    HeroRevivedEvent e   => $"   hero #{e.FigureId} revived",
                    BattleEndedEvent e   => $"== {e.Outcome}",
                    _ => null,
                };
                if (text != null)
                    TestContext.Out.WriteLine(text);
            }
        }

        [Test]
        public async Task PrintOneBattle()
        {
            SharedGameConfig config = await TestGameConfig.LoadSharedAsync();
            BattleModel battle = BattleTestHelper.Create(config, SeatKind.Sidekick, SeatKind.Sidekick);
            battle.ClientListener = new Printer { Battle = battle };
            BattleRules.StartBattle(battle, RandomPCG.CreateFromSeed(7919));
            BattleTestHelper.PlayOut(battle, 7919);
            TestContext.Out.WriteLine($"final {battle.Result.FinalScore} kills {battle.Result.Kills}");
        }
    }
}

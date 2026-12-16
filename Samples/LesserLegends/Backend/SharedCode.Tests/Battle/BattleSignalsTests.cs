using Metaplay.Core;
using Metaplay.Core.Message;
using Metaplay.Core.Serialization;
using NUnit.Framework;

namespace Game.Logic.Tests
{
    /// <summary>Signals between the players: which pings a hex makes, when a signal may be relayed, and the messages.</summary>
    [TestFixture]
    public class BattleSignalsTests : BattleFixture
    {
        [Test]
        public void PingKind_FollowsWhatStandsOnTheHex()
        {
            BattleModel battle = BattleTestHelper.CreateStarted(Config);
            Figure hero  = battle.HeroFigure(0);
            Figure enemy = battle.Figures.Find(figure => figure.Alive && !figure.IsHero);
            Assert.That(enemy, Is.Not.Null, "round 1 has enemies on the board");
            Hex empty = battle.Map.Cells.Find(cell => cell.Terrain != Terrain.Void && battle.FigureAt(cell.Hex) == null).Hex;

            Assert.That(BattleSignals.PingKindAt(battle, hero.Pos), Is.EqualTo(BattleSignalKind.Help));
            Assert.That(BattleSignals.PingKindAt(battle, enemy.Pos), Is.EqualTo(BattleSignalKind.Attack));
            Assert.That(BattleSignals.PingKindAt(battle, empty), Is.EqualTo(BattleSignalKind.Here));
        }

        [Test]
        public void Announce_PointsAtTheHexAnIntentPicks()
        {
            BattleModel battle = BattleTestHelper.CreateStarted(Config);
            Figure enemy = battle.Figures.Find(figure => figure.Alive && !figure.IsHero);
            Hex    empty = battle.Map.Cells.Find(cell => cell.Terrain != Terrain.Void && battle.FigureAt(cell.Hex) == null).Hex;

            Assert.That(BattleSignals.Announce(battle, new MoveIntent(empty)), Is.EqualTo(((Hex, BattleSignalKind)?)(empty, BattleSignalKind.Here)));
            Assert.That(BattleSignals.Announce(battle, new TargetIntent(enemy.Id)), Is.EqualTo(((Hex, BattleSignalKind)?)(enemy.Pos, BattleSignalKind.Attack)));
            Assert.That(BattleSignals.Announce(battle, new TargetIntent(battle.HeroFigure(1).Id)), Is.EqualTo(((Hex, BattleSignalKind)?)(battle.HeroFigure(1).Pos, BattleSignalKind.Help)));
            Assert.That(BattleSignals.Announce(battle, new EndHeroTurnIntent()), Is.Null, "an intent that picks no hex");

            CardId card = battle.Heroes[0].Hand[0];
            Assert.That(BattleSignals.AnnounceCard(new PlayCardIntent(card)), Is.EqualTo(card), "playing a card raises it");
            Assert.That(BattleSignals.AnnounceCard(new MoveIntent(empty)), Is.Null, "any other intent lowers it");
        }

        [Test]
        public void TheSidekick_AnnouncesItsMovesAndTargets()
        {
            // Play out a battle of two sidekicks, announcing each decision as the host does: every move and every target
            // is announced on the hex it picks, and the announcement passes the check the host relays signals with.
            BattleModel battle = BattleTestHelper.CreateSidekicks(Config, seed: 7);
            int announced = 0;
            for (int decisions = 0; decisions < 2000 && !battle.IsEnded; decisions++)
            {
                int seat = Sidekick.IsWaitingFor(battle, 0) ? 0 : Sidekick.IsWaitingFor(battle, 1) ? 1 : -1;
                if (seat < 0)
                    break;
                BattleIntent intent = Sidekick.Choose(battle, seat);
                if (BattleSignals.Announce(battle, intent) is (Hex hex, BattleSignalKind ping))
                {
                    announced++;
                    Assert.That(BattleSignals.Check(battle, ping, hex), Is.True, $"{intent.GetType().Name} at {hex}");
                    Assert.That(intent is MoveIntent || intent is TargetIntent, Is.True);
                }
                if (BattleSignals.AnnounceCard(intent) is CardId card)
                {
                    announced++;
                    Assert.That(BattleSignals.Check(battle, new BattleSignalMessage(seat, card)), Is.True, $"raising {card}");
                }
                Assert.That(BattleTestHelper.Submit(battle, seat, intent), Is.EqualTo(BattleRefusal.None));
            }
            Assert.That(announced, Is.GreaterThan(0));
        }

        [Test]
        public void APartner_IsAnotherPersonTheSidekickHasNotCovered()
        {
            BattleModel coop = BattleTestHelper.CreateStarted(Config);
            Assert.That(coop.HasHumanPartner(0), Is.True, "two people");
            new BattleCoverSeat(1).InvokeExecute(coop, commit: true);
            Assert.That(coop.HasHumanPartner(0), Is.False, "the partner's seat went to the sidekick");

            BattleModel withSidekick = BattleTestHelper.Create(Config, seat1: SeatKind.Sidekick);
            Assert.That(withSidekick.HasHumanPartner(0), Is.False, "the computer partner");
        }

        [Test]
        public void Check_TakesHexesOnTheMap_OnceTheBattleHasStarted()
        {
            BattleModel mustering = BattleTestHelper.Create(Config);
            BattleModel battle    = BattleTestHelper.CreateStarted(Config);
            Hex onMap  = battle.HeroFigure(0).Pos;
            Hex offMap = new Hex(1000, 1000);

            Assert.That(BattleSignals.Check(battle, BattleSignalKind.Here, onMap), Is.True);
            Assert.That(BattleSignals.Check(battle, BattleSignalKind.Pointer, onMap), Is.True);
            Assert.That(BattleSignals.Check(battle, BattleSignalKind.Pointer, null), Is.True, "a pointer that left the board clears it");

            Assert.That(BattleSignals.Check(mustering, BattleSignalKind.Here, onMap), Is.False, "nothing to point at during the muster");
            Assert.That(BattleSignals.Check(battle, BattleSignalKind.Here, offMap), Is.False, "a hex off the island");
            Assert.That(BattleSignals.Check(battle, BattleSignalKind.Attack, null), Is.False, "a ping needs a hex");
            Assert.That(BattleSignals.Check(battle, (BattleSignalKind)99, onMap), Is.False, "an unknown kind");

            BattleTestHelper.PlayOut(battle, seed: 1);
            Assert.That(battle.IsEnded, Is.True);
            Assert.That(BattleSignals.Check(battle, BattleSignalKind.Here, onMap), Is.False, "the battle is over");
        }

        [Test]
        public void Check_TakesARaisedCard_OnlyFromTheSeatsHand()
        {
            BattleModel mustering = BattleTestHelper.Create(Config);
            BattleModel battle    = BattleTestHelper.CreateStarted(Config);
            CardId mine   = battle.Heroes[0].Hand[0];
            CardId theirs = battle.Heroes[1].Hand.Find(card => !battle.Heroes[0].Hand.Contains(card));
            Assert.That(theirs, Is.Not.Null, "the heroes hold different cards");

            Assert.That(BattleSignals.Check(battle, new BattleSignalMessage(0, mine)), Is.True);
            Assert.That(BattleSignals.Check(battle, new BattleSignalMessage(0, card: null)), Is.True, "lowering the card");
            Assert.That(BattleSignals.Check(battle, new BattleSignalMessage(0, theirs)), Is.False, "a card the seat does not hold");
            Assert.That(BattleSignals.Check(mustering, new BattleSignalMessage(0, card: null)), Is.False, "nothing to raise during the muster");
            Assert.That(BattleSignals.Check(battle, new BattleSignalMessage(0, BattleSignalKind.Card, battle.HeroFigure(0).Pos)), Is.False, "a raised card has no hex");
            Assert.That(BattleSignals.Check(battle, new BattleSignalMessage(0, BattleSignalKind.Pointer, null)), Is.True, "the other kinds are checked as before");
        }

        [Test]
        public void Messages_SurviveTheRoundTrip_WithAndWithoutAHexOrACard()
        {
            foreach (Hex? hex in new Hex?[] { new Hex(2, -3), null })
            {
                BattleSignalMessage sent = RoundTrip(new BattleSignalMessage(1, BattleSignalKind.Pointer, hex));
                Assert.That((sent.Seat, sent.Kind, sent.Hex), Is.EqualTo((1, BattleSignalKind.Pointer, hex)));
                BattleSignalNotice notice = RoundTrip(new BattleSignalNotice(0, BattleSignalKind.Attack, hex));
                Assert.That((notice.Seat, notice.Kind, notice.Hex), Is.EqualTo((0, BattleSignalKind.Attack, hex)));
            }
            foreach (CardId card in new[] { Card("ic1"), null })
            {
                BattleSignalMessage raised = RoundTrip(new BattleSignalMessage(1, card));
                Assert.That((raised.Seat, raised.Kind, raised.Hex, raised.Card), Is.EqualTo((1, BattleSignalKind.Card, (Hex?)null, card)));
                BattleSignalNotice relayed = RoundTrip(new BattleSignalNotice(raised));
                Assert.That((relayed.Seat, relayed.Kind, relayed.Card), Is.EqualTo((1, BattleSignalKind.Card, card)));
            }
        }

        static T RoundTrip<T>(T message) where T : MetaMessage
        {
            byte[] bytes = MetaSerialization.SerializeTagged<MetaMessage>(message, MetaSerializationFlags.SendOverNetwork, logicVersion: null);
            return (T)MetaSerialization.DeserializeTagged<MetaMessage>(bytes, MetaSerializationFlags.SendOverNetwork, resolver: null, logicVersion: null);
        }
    }
}

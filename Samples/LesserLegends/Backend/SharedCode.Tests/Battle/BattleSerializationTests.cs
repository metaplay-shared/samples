using Metaplay.Core;
using Metaplay.Core.Model;
using Metaplay.Core.Serialization;
using NUnit.Framework;
using System.Collections.Generic;

namespace Game.Logic.Tests
{
    /// <summary>
    /// The battle model is sent to every client that joins, and every intent and action crosses the network,
    /// so each must survive a trip through the serializer with nothing lost.
    /// </summary>
    [TestFixture]
    public class BattleSerializationTests : BattleFixture
    {
        static T RoundTrip<T>(T value, SharedGameConfig config, MetaSerializationFlags flags)
        {
            byte[] bytes = MetaSerialization.SerializeTagged<T>(value, flags, logicVersion: null);
            return MetaSerialization.DeserializeTagged<T>(bytes, flags, config, logicVersion: null);
        }

        /// <summary>A battle some way in: figures moved and hurt, cards discarded and burned, a Deed held.</summary>
        BattleModel MidBattle()
        {
            BattleModel battle = BattleTestHelper.CreateSidekicks(Config, seed: 4242, level: 10);
            BattleTestHelper.PlayOut(battle, seed: 4242, maxIntents: 40);
            Assert.That(battle.IsEnded, Is.False, "test setup: the battle should still be running");
            Assert.That(battle.Round, Is.GreaterThan(1), "test setup");
            return battle;
        }

        [TestCase(MetaSerializationFlags.SendOverNetwork)]
        [TestCase(MetaSerializationFlags.IncludeAll)]
        public void MidBattleModel_SurvivesTheRoundTrip(MetaSerializationFlags flags)
        {
            BattleModel original = MidBattle();
            BattleModel restored = RoundTrip(original, Config, flags);
            restored.GameConfig = Config;

            Assert.That(PrettyPrint.Verbose(restored).ToString(), Is.EqualTo(PrettyPrint.Verbose(original).ToString()));
            // The printout covers every member; a few direct checks guard against it printing too little.
            Assert.That(restored.Round, Is.EqualTo(original.Round));
            Assert.That(restored.Figures.ConvertAll(figure => (figure.Pos, figure.Hp, figure.Alive)),
                        Is.EqualTo(original.Figures.ConvertAll(figure => (figure.Pos, figure.Hp, figure.Alive))));
            Assert.That(restored.Heroes[0].Hand, Is.EqualTo(original.Heroes[0].Hand));
            Assert.That(restored.Seats[1].Deck, Is.EqualTo(original.Seats[1].Deck));
        }

        [Test]
        public void RestoredModel_PlaysOnIdentically()
        {
            BattleModel original = MidBattle();
            BattleModel restored = RoundTrip(original, Config, MetaSerializationFlags.SendOverNetwork);
            restored.GameConfig = Config;

            BattleTestHelper.PlayOut(original, seed: 99);
            BattleTestHelper.PlayOut(restored, seed: 99);

            Assert.That(restored.IsEnded, Is.True);
            Assert.That(restored.ActionCount, Is.EqualTo(original.ActionCount));
            Assert.That(restored.Score, Is.EqualTo(original.Score));
            Assert.That(PrettyPrint.Verbose(restored.Result).ToString(), Is.EqualTo(PrettyPrint.Verbose(original.Result).ToString()));
        }

        static IEnumerable<BattleIntent> EveryIntent()
        {
            yield return new PlayCardIntent(CardId.FromString("ic3"));
            yield return new MoveIntent(new Hex(-2, 5));
            yield return new TargetIntent(7);
            yield return new SkipStepIntent();
            yield return new EndTurnIntent();
            yield return new EndHeroTurnIntent();
            yield return new RetreatIntent(true);
            yield return new RetreatAnswerIntent(false);
        }

        [TestCaseSource(nameof(EveryIntent))]
        public void Intent_SurvivesTheRoundTrip(BattleIntent intent)
        {
            BattleIntent restored = RoundTrip(intent, Config, MetaSerializationFlags.SendOverNetwork);
            Assert.That(restored.GetType(), Is.EqualTo(intent.GetType()));
            Assert.That(PrettyPrint.Verbose(restored).ToString(), Is.EqualTo(PrettyPrint.Verbose(intent).ToString()));
        }

        static IEnumerable<ModelAction> EveryAction()
        {
            yield return new BattleSeatAction(1, 0xFEEDFACECAFEUL, new TargetIntent(4), requestId: 7);
            yield return new BattleSetPresence(1, isConnected: true, 0xC0FFEEUL);
            yield return new BattleSetGrace(0, MetaDuration.FromSeconds(30));
            yield return new BattleSetGrace(0, null);
            yield return new BattleCoverSeat(1);
            yield return new BattleDeadlineLapsed(BattleDeadlineKind.Muster, 77UL);
            yield return new BattleSetResultAck(0);
            yield return new BattleAbandon();
            yield return new BattleSeatDeclined(1, 88UL);
        }

        [TestCaseSource(nameof(EveryAction))]
        public void Action_SurvivesTheRoundTrip(ModelAction action)
        {
            ModelAction restored = RoundTrip(action, Config, MetaSerializationFlags.SendOverNetwork);
            Assert.That(restored.GetType(), Is.EqualTo(action.GetType()));
            string printed = PrettyPrint.Verbose(restored).ToString();
            Assert.That(printed, Is.EqualTo(PrettyPrint.Verbose(action).ToString()));
        }
    }
}

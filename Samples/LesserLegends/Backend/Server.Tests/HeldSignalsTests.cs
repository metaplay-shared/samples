using Game.Logic;
using Game.Logic.Tests;
using Game.Server.Battle;
using NUnit.Framework;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Game.Server.Tests
{
    /// <summary>
    /// The pointers and raised cards the host keeps for each seat: what a player who joins is shown, and when the host
    /// takes them away.
    /// </summary>
    [TestFixture]
    public class HeldSignalsTests
    {
        SharedGameConfig _config;

        [OneTimeSetUp]
        public async Task SetUp()
        {
            _config = await TestGameConfig.LoadSharedAsync();
        }

        static BattleSignalMessage RaiseFirstCard(BattleModel battle, int seat)
            => new BattleSignalMessage(seat, battle.Heroes[seat].Hand[0]);

        static string Describe(BattleSignalNotice notice)
            => $"{notice.Seat} {notice.Kind} {(notice.Kind == BattleSignalKind.Card ? notice.Card?.ToString() ?? "-" : notice.Hex?.ToString() ?? "-")}";

        static List<string> Describe(List<BattleSignalNotice> notices) => notices.ConvertAll(Describe);

        [Test]
        public void APlayersPointerAndCard_AreShownToAPlayerWhoJoins()
        {
            BattleModel battle = BattleTestHelper.CreateStarted(_config);
            HeldSignals held   = new HeldSignals();
            Hex         hex    = battle.HeroFigure(1).Pos;
            BattleSignalMessage card = RaiseFirstCard(battle, 0);

            held.FromPlayer(new BattleSignalMessage(0, BattleSignalKind.Pointer, hex));
            held.FromPlayer(card);
            held.FromPlayer(new BattleSignalMessage(0, BattleSignalKind.Attack, hex));

            Assert.That(Describe(held.Current()), Is.EqualTo(new[] { $"0 Pointer {hex}", $"0 Card {card.Card}" }), "a ping is not kept");
            Assert.That(held.ClearStale(battle), Is.Empty, "a connected player's signals stay");

            held.FromPlayer(new BattleSignalMessage(0, card: null));
            Assert.That(Describe(held.Current()), Is.EqualTo(new[] { $"0 Pointer {hex}" }), "a lowered card is not shown");
        }

        [Test]
        public void ADisconnectedPlayersSignals_AreTakenAway()
        {
            BattleModel battle = BattleTestHelper.CreateStarted(_config);
            HeldSignals held   = new HeldSignals();
            Hex         hex    = battle.HeroFigure(1).Pos;
            held.FromPlayer(new BattleSignalMessage(1, BattleSignalKind.Pointer, hex));
            held.FromPlayer(RaiseFirstCard(battle, 1));

            new BattleSetPresence(1, isConnected: false, seed: 1).InvokeExecute(battle, commit: true);

            Assert.That(Describe(held.ClearStale(battle)), Is.EqualTo(new[] { "1 Pointer -", "1 Card -" }));
            Assert.That(held.Current(), Is.Empty);
            Assert.That(held.ClearStale(battle), Is.Empty, "each is taken away once");
        }

        [Test]
        public void APlayersSignals_GoWhenThePartnersSeatGoesToTheSidekick()
        {
            // Nobody is left to see them, and the player's client sends nothing more, so it could not take them back.
            BattleModel battle = BattleTestHelper.CreateStarted(_config);
            HeldSignals held   = new HeldSignals();
            held.FromPlayer(new BattleSignalMessage(0, BattleSignalKind.Pointer, battle.HeroFigure(1).Pos));
            held.FromPlayer(RaiseFirstCard(battle, 0));

            new BattleCoverSeat(1).InvokeExecute(battle, commit: true);

            Assert.That(Describe(held.ClearStale(battle)), Is.EqualTo(new[] { "0 Pointer -", "0 Card -" }));
        }

        [Test]
        public void ARaisedCard_GoesWhenItLeavesTheHand()
        {
            BattleModel battle = BattleTestHelper.CreateStarted(_config);
            HeldSignals held   = new HeldSignals();
            CardId      card   = battle.Heroes[0].Hand.Find(inHand => BattleRules.CanPlayCard(battle, 0, inHand));
            Assert.That(card, Is.Not.Null, "round 1 has a card to play");
            held.FromPlayer(new BattleSignalMessage(0, card));

            Assert.That(BattleTestHelper.Submit(battle, 0, new PlayCardIntent(card)), Is.EqualTo(BattleRefusal.None));

            Assert.That(Describe(held.ClearStale(battle)), Is.EqualTo(new[] { "0 Card -" }));
        }

        [Test]
        public void TheSidekicksSignals_GoWhenThePlayerTakesTheSeatBack()
        {
            BattleModel battle = BattleTestHelper.CreateStarted(_config);
            HeldSignals held   = new HeldSignals();
            Hex         hex    = battle.HeroFigure(0).Pos;
            CardId      card   = battle.Heroes[1].Hand[0];
            new BattleCoverSeat(1).InvokeExecute(battle, commit: true);

            Assert.That(Describe(new List<BattleSignalNotice> { held.SidekickCard(1, card), held.SidekickPointer(1, hex) }),
                Is.EqualTo(new[] { $"1 Card {card}", $"1 Pointer {hex}" }));
            Assert.That(held.SidekickCard(1, card), Is.Null, "the same card is not announced again");
            Assert.That(held.ClearStale(battle), Is.Empty, "the sidekick plays the seat");

            // The player comes back: the seat is theirs again, and what the sidekick showed goes.
            new BattleSetPresence(1, isConnected: true, seed: 1).InvokeExecute(battle, commit: true);
            Assert.That(battle.Seats[1].IsBotDriven, Is.False);
            Assert.That(Describe(held.ClearStale(battle)), Is.EqualTo(new[] { "1 Pointer -", "1 Card -" }));
        }

        [Test]
        public void EverySignal_GoesWhenTheBattleEnds()
        {
            BattleModel battle = BattleTestHelper.CreateStarted(_config);
            HeldSignals held   = new HeldSignals();
            held.FromPlayer(new BattleSignalMessage(0, BattleSignalKind.Pointer, battle.HeroFigure(0).Pos));
            held.FromPlayer(new BattleSignalMessage(1, BattleSignalKind.Pointer, battle.HeroFigure(1).Pos));

            BattleTestHelper.PlayOut(battle, seed: 1);
            Assert.That(battle.IsEnded, Is.True);

            Assert.That(Describe(held.ClearStale(battle)), Is.EqualTo(new[] { "0 Pointer -", "1 Pointer -" }));
            Assert.That(held.Current(), Is.Empty);
        }
    }
}

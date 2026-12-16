using Metaplay.Core;
using NUnit.Framework;
using System.Collections.Generic;

namespace Game.Logic.Tests
{
    /// <summary>The muster before the fight, and how each round opens and closes the party turn.</summary>
    [TestFixture]
    public class MusterAndRoundTests : BattleFixture
    {
        static readonly BattleTimings Paced = new BattleTimings
        {
            Muster = MetaDuration.FromSeconds(45),
            Turn   = MetaDuration.FromSeconds(90),
        };

        static void Arrive(BattleModel battle, int seat, ulong seed = 1) => BattleTestHelper.Arrive(battle, seat, seed);

        #region Muster

        [Test]
        public void Muster_WaitsForEveryHumanSeat()
        {
            BattleModel battle = BattleTestHelper.Create(Config);
            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Muster));

            Arrive(battle, 0);
            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Muster), "one player is not enough to start");
            Assert.That(battle.Seats[0].HasArrived, Is.True);
            Assert.That(battle.Seats[0].IsConnected, Is.True);

            Arrive(battle, 1);
            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Heroes));
            Assert.That(battle.Round, Is.EqualTo(1));
        }

        [Test]
        public void Muster_WithTheSidekick_StartsWhenThePlayerArrives()
        {
            BattleModel battle = BattleTestHelper.Create(Config, seat1: SeatKind.Sidekick);
            Arrive(battle, 0);
            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Heroes));
        }

        [Test]
        public void SeatsOfPlayer_ListsBothSeatsWhenOnePlayerPlaysBothHeroes()
        {
            BattleModel battle = BattleTestHelper.Create(Config);
            EntityId player = battle.Seats[0].PlayerId;
            Assert.That(battle.SeatsOfPlayer(player), Is.EqualTo(new[] { 0 }));
            Assert.That(battle.IsOnePlayer, Is.False);

            battle.Seats[1].PlayerId = player;
            Assert.That(battle.SeatsOfPlayer(player), Is.EqualTo(new[] { 0, 1 }));
            Assert.That(battle.IsOnePlayer, Is.True);
            Assert.That(battle.SeatsOfPlayer(EntityId.None), Is.Empty);
        }

        [Test]
        public void Arrival_StartsTheBattleWithTheOpeningDraw()
        {
            BattleModel battle = BattleTestHelper.Create(Config);
            battle.Seats[0].IslandVote = Island("agora");
            Arrive(battle, 0);
            Arrive(battle, 1);

            Assert.That(battle.Island, Is.EqualTo(Island("agora")));
            BattleMap map = battle.Map;
            for (int seat = 0; seat < BattleSeats.Count; seat++)
            {
                HeroState state = battle.Heroes[seat];
                Assert.That(state.Hand, Has.Count.EqualTo(Config.Global.HandSize), "the opening draw");
                Assert.That(state.DrawPile, Has.Count.EqualTo(Config.Global.DeckSize - Config.Global.HandSize));
                Assert.That(state.Hand, Is.SubsetOf(battle.Seats[seat].Deck));
                Assert.That(state.Hand, Is.Unique);
                Assert.That(state.CardsPlayed, Is.EqualTo(0));
                Assert.That(state.TurnEnded, Is.False);
                Figure hero = battle.HeroFigure(seat);
                Assert.That(hero.Id, Is.EqualTo(seat));
                Assert.That(hero.Pos, Is.EqualTo(map.HeroStarts[seat]));
                Assert.That(hero.Hp, Is.EqualTo(Config.Heroes[battle.Seats[seat].Hero].Hp));
                Assert.That(hero.Alive, Is.True);
            }
            Assert.That(battle.AliveEnemyCount, Is.EqualTo(Config.Islands[Island("agora")].WaveFor(1).Count), "the first wave");
        }

        [Test]
        public void Arrival_AfterTheStart_ChangesNothingButPresence()
        {
            BattleModel battle = BattleTestHelper.CreateStarted(Config);
            new BattleSetPresence(1, isConnected: false, 1).InvokeExecute(battle, commit: true);
            Arrive(battle, 1, seed: 9);
            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Heroes));
            Assert.That(battle.Round, Is.EqualTo(1));
            Assert.That(battle.Seats[1].IsConnected, Is.True);
        }

        [Test]
        public void OpeningDraw_FollowsTheSeed()
        {
            List<List<CardId>> hands = new List<List<CardId>>();
            HashSet<string>    seen  = new HashSet<string>();
            for (ulong seed = 1; seed <= 20; seed++)
            {
                BattleModel battle = BattleTestHelper.CreateStarted(Config, seed: seed);
                hands.Add(battle.Heroes[0].Hand);
                seen.Add(string.Join(",", battle.Heroes[0].Hand));
            }
            Assert.That(BattleTestHelper.CreateStarted(Config, seed: 1).Heroes[0].Hand, Is.EqualTo(hands[0]), "the same seed deals the same hand");
            Assert.That(seen.Count, Is.GreaterThan(1), "different seeds deal different hands");
        }

        [Test]
        public void DifferingVotes_PickOneOfTheTwo()
        {
            HashSet<IslandId> picked = new HashSet<IslandId>();
            for (ulong seed = 1; seed <= 40; seed++)
            {
                BattleModel battle = BattleTestHelper.Create(Config);
                battle.Seats[0].IslandVote = Island("agora");
                battle.Seats[1].IslandVote = Island("stair");
                Arrive(battle, 0, seed);
                Arrive(battle, 1, seed);
                picked.Add(battle.Island);
            }
            Assert.That(picked, Is.EquivalentTo(new[] { Island("agora"), Island("stair") }));
        }

        [Test]
        public void OneVote_IsTheIsland()
        {
            for (ulong seed = 1; seed <= 10; seed++)
            {
                BattleModel battle = BattleTestHelper.Create(Config);
                battle.Seats[1].IslandVote = Island("stair");
                Arrive(battle, 0, seed);
                Arrive(battle, 1, seed);
                Assert.That(battle.Island, Is.EqualTo(Island("stair")));
            }
        }

        [Test]
        public void ContentTheBattleDoesNotKnow_IsLeftOut()
        {
            List<BattleSeat> seats = new List<BattleSeat>
            {
                BattleTestHelper.Seat(Config, BattleTestHelper.Thessa, SeatKind.Human, index: 0),
                BattleTestHelper.Seat(Config, BattleTestHelper.Evadne, SeatKind.Human, index: 1),
            };
            seats[0].IslandVote = Island("atlantis");
            seats[0].Deck[0]    = Card("nosuchcard");
            seats[0].TestDrive  = Card("nosuchcard");
            seats[0].Deeds      = new List<DeedId> { Deed("nosuchdeed"), Deed("doorholds") };
            BattleModel battle = new BattleModel { GameConfig = Config };
            BattleRules.Setup(battle, seats, default);

            Assert.That(seats[0].IslandVote, Is.Null, "the vote for an unknown island counts as none");
            Assert.That(seats[0].Deck, Has.Count.EqualTo(Config.Global.DeckSize - 1));
            Assert.That(seats[0].Deck, Has.None.EqualTo(Card("nosuchcard")));
            Assert.That(seats[0].TestDrive, Is.Null, "a test drive the deck no longer holds is none");
            Assert.That(seats[0].Deeds, Is.EqualTo(new[] { Deed("doorholds") }));
            Assert.That(seats[1].Deck, Has.Count.EqualTo(Config.Global.DeckSize), "a seat the battle knows in full is untouched");
        }

        [Test]
        public void AHeroTheBattleDoesNotKnow_RefusesTheBattle()
        {
            List<BattleSeat> seats = new List<BattleSeat>
            {
                BattleTestHelper.Seat(Config, BattleTestHelper.Thessa, SeatKind.Human, index: 0),
                BattleTestHelper.Seat(Config, BattleTestHelper.Evadne, SeatKind.Human, index: 1),
            };
            seats[1].Hero = HeroId.FromString("nosuchhero");
            BattleModel battle = new BattleModel { GameConfig = Config };

            Assert.That(() => BattleRules.Setup(battle, seats, default), Throws.InvalidOperationException);
        }

        [Test]
        public void NoVotes_DrawFromTheIslandsEverySeatMayPlay()
        {
            int courtLevel = Config.Islands[Island("court")].RequiredLevel;
            HashSet<IslandId> picked = new HashSet<IslandId>();
            for (ulong seed = 1; seed <= 40; seed++)
            {
                BattleModel battle = BattleTestHelper.Create(Config, level: courtLevel);
                battle.Seats[1].Level = 1;
                Arrive(battle, 0, seed);
                Arrive(battle, 1, seed);
                picked.Add(battle.Island);
            }
            Assert.That(picked, Is.EquivalentTo(Config.IslandsFor(1).ConvertAll(island => island.Id)), "never an island above the lower level");
            Assert.That(picked, Does.Not.Contain(Island("court")));
        }

        [Test]
        public void MusterDeadline_CoversSeatsThatNeverArrived()
        {
            BattleModel battle = BattleTestHelper.Create(Config, timings: Paced);
            Assert.That(battle.Pacing.DeadlineKind, Is.EqualTo(BattleDeadlineKind.Muster));
            battle.Seats[0].IslandVote = Island("stair");
            Arrive(battle, 0);

            BattleDeadlineLapsed lapse = new BattleDeadlineLapsed(BattleDeadlineKind.Muster, seed: 5);
            Assert.That(lapse.Check(battle), Is.EqualTo(BattleRefusal.None));
            lapse.InvokeExecute(battle, commit: true);

            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Heroes));
            Assert.That(battle.Island, Is.EqualTo(Island("stair")), "the only vote");
            Assert.That(battle.Seats[1].IsCovered, Is.True);
            Assert.That(battle.Seats[0].IsCovered, Is.False);
            Assert.That(battle.Heroes[1].Hand, Has.Count.EqualTo(Config.Global.HandSize));
            Assert.That(battle.Pacing.DeadlineKind, Is.EqualTo(BattleDeadlineKind.Turn), "the turn clock is running");
        }

        [TestCase(SeatKind.Human)]
        [TestCase(SeatKind.Sidekick)]
        public void MusterDeadline_AbandonsWhenNobodyArrived(SeatKind seat1)
        {
            BattleModel battle = BattleTestHelper.Create(Config, seat1: seat1, timings: Paced);

            new BattleDeadlineLapsed(BattleDeadlineKind.Muster, seed: 5).InvokeExecute(battle, commit: true);

            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Ended));
            Assert.That(battle.Result.Outcome, Is.EqualTo(BattleOutcome.Abandoned));
            Assert.That(battle.Result.Renown, Is.EqualTo(0));
            Assert.That(battle.Result.FinalScore, Is.EqualTo(0));
        }

        [TestCase(true)]
        [TestCase(false)]
        public void ASeatDeclined_StartsTheBattleWithTheSidekick_AsSoonAsThePartnerIsHere(bool partnerFirst)
        {
            BattleModel battle = BattleTestHelper.Create(Config, timings: Paced);
            if (partnerFirst)
                Arrive(battle, 0);

            new BattleSeatDeclined(1, seed: 5).InvokeExecute(battle, commit: true);
            Assert.That(battle.Phase, Is.EqualTo(partnerFirst ? BattlePhase.Heroes : BattlePhase.Muster), "no wait for the muster's deadline");
            if (!partnerFirst)
                Arrive(battle, 0);

            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Heroes));
            Assert.That(battle.Seats[1].IsCovered, Is.True);
            Assert.That(battle.Seats[0].IsCovered, Is.False);
            Assert.That(battle.ResultAcked[1], Is.True, "the account that declined records no result");
            Assert.That(battle.ResultAcked[0], Is.False);
        }

        [Test]
        public void ASeatDeclined_WithNoOtherPerson_AbandonsTheBattle_AndNoResultIsOwed()
        {
            BattleModel battle = BattleTestHelper.Create(Config, seat1: SeatKind.Sidekick, timings: Paced);

            new BattleSeatDeclined(0, seed: 5).InvokeExecute(battle, commit: true);

            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Ended));
            Assert.That(battle.Result.Outcome, Is.EqualTo(BattleOutcome.Abandoned));
            Assert.That(battle.AllSeatsAcked, Is.True);
        }

        [Test]
        public void ASeatDeclined_WhileThePartnerWhoArrivedIsCovered_StartsTheBattle()
        {
            // The partner arrived, then disconnected, and the grace ran out: the partner may still come back.
            BattleModel battle = BattleTestHelper.Create(Config, timings: Paced);
            Arrive(battle, 0);
            new BattleCoverSeat(0).InvokeExecute(battle, commit: true);

            new BattleSeatDeclined(1, seed: 5).InvokeExecute(battle, commit: true);

            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Heroes));
        }

        [Test]
        public void ASeatDeclined_IsRefused_OnceItsPlayerArrived_ForTheSidekicksSeat_AndAfterTheMuster()
        {
            BattleModel battle = BattleTestHelper.Create(Config, seat1: SeatKind.Sidekick, timings: Paced);
            Assert.That(new BattleSeatDeclined(1, 1).Check(battle), Is.EqualTo(BattleRefusal.Illegal), "the sidekick's own seat");
            Assert.That(new BattleSeatDeclined(2, 1).Check(battle), Is.EqualTo(BattleRefusal.NotASeat));

            BattleModel coop = BattleTestHelper.Create(Config, timings: Paced);
            Arrive(coop, 0);
            Assert.That(new BattleSeatDeclined(0, 1).Check(coop), Is.EqualTo(BattleRefusal.Illegal), "the player is here");
            Arrive(coop, 1);
            Assert.That(new BattleSeatDeclined(1, 1).Check(coop), Is.EqualTo(BattleRefusal.WrongPhase), "the battle has started");
        }

        [Test]
        public void DeadlineLapse_OfTheWrongKindIsRefused()
        {
            BattleModel battle = BattleTestHelper.Create(Config, timings: Paced);
            Assert.That(new BattleDeadlineLapsed(BattleDeadlineKind.Turn, 1).Check(battle), Is.EqualTo(BattleRefusal.WrongPhase));

            BattleModel unpaced = BattleTestHelper.Create(Config);
            Assert.That(new BattleDeadlineLapsed(BattleDeadlineKind.Muster, 1).Check(unpaced), Is.EqualTo(BattleRefusal.WrongPhase), "no deadline was armed");
        }

        #endregion

        #region Rounds

        [Test]
        public void PartyTurn_EndsWhenBothHeroesHaveEnded()
        {
            BattleModel battle = Empty();
            Do(battle, 0, new EndTurnIntent());
            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Heroes), "one hero is still acting");
            Assert.That(battle.Round, Is.EqualTo(1));

            RecordingBattleListener events = Record(battle);
            Do(battle, 1, new EndTurnIntent());

            Assert.That(battle.Round, Is.EqualTo(2));
            Assert.That(battle.Phase, Is.EqualTo(BattlePhase.Heroes));
            int enemyPhase = events.Events.FindIndex(ev => ev is EnemyPhaseStartedEvent);
            int nextRound  = events.Events.FindIndex(ev => ev is RoundStartedEvent);
            Assert.That(enemyPhase, Is.GreaterThanOrEqualTo(0));
            Assert.That(nextRound, Is.GreaterThan(enemyPhase), "the enemies act before the next round");
        }

        [Test]
        public void PartyTurn_CannotCloseWithACardInPlay()
        {
            BattleModel battle = Empty();
            // Measured Force: attack 3 range 3, which waits for a target.
            Play(battle, 0, "ic4");
            Assert.That(battle.Heroes[0].HasActiveCard, Is.True, "test setup");
            // No rule ends a turn with a card in play; force it, as a path that skipped CanEndHeroTurn would.
            foreach (HeroState hero in battle.Heroes)
                hero.TurnEnded = true;

            Assert.Throws<System.InvalidOperationException>(() => BattleRules.TryFinishPartyTurn(battle, RandomPCG.CreateFromSeed(1)));
            Assert.That((battle.Phase, battle.Round), Is.EqualTo((BattlePhase.Heroes, 1)), "nothing changed before the throw");
        }

        [Test]
        public void NextRound_RefillsCardPlaysAndDrawsUpToTheHandSize()
        {
            BattleModel battle = BattleTestHelper.CreateStarted(Config);
            HeroState   hero   = battle.Heroes[0];
            CardId      played = hero.Hand.Find(card => !Config.Cards[card].Exhaust);
            CardId      kept   = hero.Hand.Find(card => card != played);
            Assert.That(played, Is.Not.Null, "test setup: the opening hand has a plain card");
            Do(battle, 0, new PlayCardIntent(played));
            while (hero.HasActiveCard)
                Do(battle, 0, new SkipStepIntent());
            Assert.That(hero.CardsPlayed, Is.EqualTo(1), "test setup");

            EndPartyTurn(battle);

            Assert.That(hero.CardsPlayed, Is.EqualTo(0), "the new turn has all its card plays");
            Assert.That(hero.Hand, Has.Count.EqualTo(Config.Global.HandSize));
            Assert.That(hero.Hand, Does.Contain(kept), "the hand is kept between turns");
            Assert.That(hero.TurnEnded, Is.False);
        }

        [Test]
        public void Draw_TakesTheDiscardPileBackWhenTheDrawPileRunsOut()
        {
            BattleModel battle = Empty();
            HeroState   hero   = battle.Heroes[0];
            hero.Hand.Clear();
            hero.Discard.AddRange(battle.Seats[0].Deck);
            RecordingBattleListener events = Record(battle);

            EndPartyTurn(battle);

            Assert.That(hero.Hand, Has.Count.EqualTo(Config.Global.HandSize));
            Assert.That(hero.Discard, Is.Empty);
            Assert.That(hero.DrawPile, Has.Count.EqualTo(Config.Global.DeckSize - Config.Global.HandSize));
            Assert.That(events.Events.Exists(ev => ev is ReshuffledEvent reshuffled && reshuffled.Seat == 0), Is.True);
        }

        [Test]
        public void Draw_WithNothingLeftToDraw_LeavesTheHandShort()
        {
            BattleModel battle = Empty();
            HeroState   hero   = battle.Heroes[0];
            hero.Hand = new List<CardId> { Card("ic1") };
            hero.Exhausted.AddRange(battle.Seats[0].Deck.FindAll(card => card != Card("ic1")));

            EndPartyTurn(battle);

            Assert.That(hero.Hand, Is.EqualTo(new List<CardId> { Card("ic1") }));
        }

        [Test]
        public void EnemyOrder_LowerInitiativeFirst_ThenOlderEnemies()
        {
            BattleModel battle = Empty();
            Figure guard    = AddEnemy(battle, "guard", Cell(11, 2));
            Figure slinger  = AddEnemy(battle, "slinger", Cell(10, 2));
            Figure guard2   = AddEnemy(battle, "guard", Cell(11, 1));
            Assert.That(Config.Enemies[Enemy("slinger")].Init, Is.LessThan(Config.Enemies[Enemy("guard")].Init), "test setup");

            Assert.That(BattleRules.EnemyOrder(battle).ConvertAll(figure => figure.Id), Is.EqualTo(new List<int> { slinger.Id, guard.Id, guard2.Id }));
        }

        [Test]
        public void TurnDeadline_IsArmedForEachPartyTurn()
        {
            BattleModel battle = Empty(timings: Paced);
            Assert.That(battle.Pacing.DeadlineKind, Is.EqualTo(BattleDeadlineKind.Turn));
            MetaTime? first = battle.Pacing.DeadlineAt;
            Assert.That(first, Is.Not.Null);

            EndPartyTurn(battle);
            Assert.That(battle.Round, Is.EqualTo(2));
            Assert.That(battle.Pacing.DeadlineKind, Is.EqualTo(BattleDeadlineKind.Turn));
            Assert.That(battle.Pacing.DeadlineAt, Is.Not.Null);
        }

        [Test]
        public void TurnDeadline_OnePlayerWithBothHeroes_GetsTheTurnTimeForEachHero()
        {
            BattleModel pair = BattleTestHelper.CreateStarted(Config, timings: Paced);
            BattleModel solo = BattleTestHelper.Create(Config, timings: Paced);
            solo.Seats[1].PlayerId = solo.Seats[0].PlayerId;
            Arrive(solo, 0);
            Arrive(solo, 1);
            Assert.That(solo.Phase, Is.EqualTo(BattlePhase.Heroes));

            MetaDuration presentation = Paced.Presentation;
            Assert.That(pair.Pacing.DeadlineAt!.Value - pair.CurrentTime, Is.EqualTo(Paced.Turn + presentation));
            Assert.That(solo.Pacing.DeadlineAt!.Value - solo.CurrentTime, Is.EqualTo(Paced.Turn * BattleSeats.Count + presentation));
        }

        [Test]
        public void TurnDeadline_WithoutPacing_IsNotArmed()
        {
            BattleModel battle = Empty();
            Assert.That(battle.Pacing.DeadlineKind, Is.EqualTo(BattleDeadlineKind.None));
            Assert.That(battle.Pacing.DeadlineAt, Is.Null);
        }

        #endregion
    }
}
